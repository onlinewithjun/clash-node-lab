#Requires -Version 5.1
<#
.SYNOPSIS
Restores a saved Selector choice and Mihomo routing mode using local IPC.
.DESCRIPTION
Run manually on the same Windows account that made the switch, with the Clash
Verge core running. The lab server and internet access are unnecessary.
The script identifies the exact active pipe using the generated Clash Verge
runtime config and the same owner's service pipe. It checks current state,
restores the Selector before mode, and verifies both.
It retains the rollback file and never closes existing connections.

The lab writes a private UTF-8 JSON object before the switch:
{"mode":"global","group":"Example","selected":"Old","groupExpected":"New"}
groupExpected is the intended post-switch choice. scope=selector guards against
overwriting subsequent manual mode changes. Legacy records can omit it
but cannot detect a choice changed before recovery began. An already restored
choice permits resuming after a partial recovery. The record stores the old
mode only. Check that restoring it is still intended after any manual change.
.PARAMETER RollbackPath
Private record path. Default is %LOCALAPPDATA%\ClashNodeLab\rollback.json.
.PARAMETER RuntimeConfig
Generated clash-verge.yaml. Supply the current file explicitly for portable
or development installs.
.PARAMETER WhatIf
Runs the read-only checks and describes pending changes.
.EXAMPLE
powershell -ExecutionPolicy Bypass -File Recover.ps1 -WhatIf
.EXAMPLE
powershell -ExecutionPolicy Bypass -File Recover.ps1
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param([string]$RollbackPath, [string]$RuntimeConfig)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

function Read-LocalText([string]$FilePath, [string]$Description, [int]$MaxBytes) {
    try {
        $fullPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($FilePath)
        if ($fullPath -notmatch '^[A-Za-z]:\\') { throw 'Local drive required.' }
        $file = [System.IO.FileInfo]::new($fullPath)
        if ($file.Length -gt $MaxBytes) { throw 'File is too large.' }
        Get-Content -LiteralPath $file.FullName -Encoding UTF8 -Raw
    } catch {
        throw "Cannot read the $Description from a local drive."
    }
}

function Get-ControllerPipe {
    $yaml = Read-LocalText $RuntimeConfig 'Clash Verge runtime config' (16MB)
    $entries = [regex]::Matches($yaml, '(?m)^external-controller-pipe:[ \t]*(?<value>[^\r\n]*)')
    if ($entries.Count -ne 1) {
        throw 'The runtime config must contain exactly one external-controller-pipe setting.'
    }
    $value = $entries[0].Groups['value'].Value
    $entry = [regex]::Match($value, '\A(?:"(?<quoted>[^"]*)"|''(?<single>[^'']*)''|(?<plain>[^\s#]+))(?:[ \t]+#[^\r\n]*)?[ \t]*\z')
    if (!$entry.Success) { throw 'The runtime config has an unsupported pipe setting.' }
    if ($entry.Groups['quoted'].Success) {
        $path = $entry.Groups['quoted'].Value.Replace('\\', '\')
    } elseif ($entry.Groups['single'].Success) {
        $path = $entry.Groups['single'].Value
    } else {
        $path = $entry.Groups['plain'].Value
    }
    if ($path -notmatch '\A\\\\\.\\pipe\\(?<name>[A-Za-z0-9_.-]{1,240})\z') {
        throw 'The configured controller is not a supported local Windows named pipe.'
    }
    $name = $Matches['name']
    $possible = @($name)
    # The app writes the sidecar path, while the Windows service uses the same
    # owner key under its own namespace. Ignore every other user's pipe.
    if ($name -match '\Averge-mihomo-sidecar-release-([0-9a-f]{64})\z') {
        $possible += 'verge-mihomo-production-' + $Matches[1]
    }
    if ($name -match '\Averge-mihomo-production-([0-9a-f]{64})\z') {
        $possible += 'verge-mihomo-sidecar-release-' + $Matches[1]
    }
    try {
        $live = [System.IO.Directory]::GetFiles('\\.\pipe\')
    } catch {
        throw 'Cannot inspect the local named-pipe directory.'
    }
    $active = @($possible | Where-Object { $live -contains ('\\.\pipe\' + $_) })
    if ($active.Count -ne 1) {
        throw 'There is no unique active Clash Verge pipe for the configured instance.'
    }
    $active[0]
}

function Wait-PipeTask([System.Threading.Tasks.Task]$Task, [System.Diagnostics.Stopwatch]$Clock) {
    $remaining = 5000 - [int]$Clock.ElapsedMilliseconds
    if ($remaining -le 0 -or !$Task.Wait($remaining)) { throw 'Controller request timed out.' }
}

function Invoke-PipeHttp([string]$Method, [string]$Endpoint, [string]$Label, [hashtable]$Payload) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $pipe = [System.IO.Pipes.NamedPipeClientStream]::new(
        '.', $controllerPipe, [System.IO.Pipes.PipeDirection]::InOut,
        [System.IO.Pipes.PipeOptions]::Asynchronous,
        [System.Security.Principal.TokenImpersonationLevel]::Identification
    )
    $response = [System.IO.MemoryStream]::new()
    $utf8 = [System.Text.UTF8Encoding]::new($false, $true)
    $crlf = [string][char]13 + [char]10
    try {
        # HTTP/1.0 with connection close keeps the response unchunked.
        $headers = @("$Method $Endpoint HTTP/1.0", 'Host: localhost', 'Connection: close')
        $json = ''
        if ($null -ne $Payload) {
            $json = ConvertTo-Json -InputObject $Payload -Compress
            $headers += 'Content-Type: application/json', "Content-Length: $($utf8.GetByteCount($json))"
        }
        $bytes = $utf8.GetBytes(($headers -join $crlf) + $crlf + $crlf + $json)
        $pipe.Connect(2000)
        Wait-PipeTask ($pipe.WriteAsync($bytes, 0, $bytes.Length)) $clock
        $buffer = [byte[]]::new(8192)
        do {
            $read = $pipe.ReadAsync($buffer, 0, $buffer.Length)
            Wait-PipeTask $read $clock
            $count = $read.Result
            $response.Write($buffer, 0, $count)
            if ($response.Length -gt 2MB) { throw 'Controller response exceeds the size limit.' }
        } while ($count -gt 0)
        $bytes = $response.ToArray()
    } catch {
        throw "$Label failed while exchanging data with the configured local controller."
    } finally {
        $pipe.Dispose()
        $response.Dispose()
    }

    $ascii = [System.Text.Encoding]::ASCII.GetString($bytes)
    $headerEnd = $ascii.IndexOf($crlf + $crlf, [System.StringComparison]::Ordinal)
    if ($headerEnd -lt 0 -or $headerEnd -gt 16384 -or
        $ascii -notmatch '\AHTTP/1\.[01] ([0-9]{3})(?: |\r\n)') {
        throw "$Label returned an invalid HTTP response."
    }
    $status = [int]$Matches[1]
    $expected = if ($Method -eq 'GET') { 200 } else { 204 }
    if ($status -ne $expected) { throw "$Label returned unexpected HTTP status $status (expected $expected)." }
    $headers = $ascii.Substring(0, $headerEnd)
    $bodyOffset = $headerEnd + 4
    $bodyLength = $bytes.Length - $bodyOffset
    $lengths = [regex]::Matches($headers, '(?im)^Content-Length:[ \t]*([0-9]+)[ \t]*\r?$')
    if ($headers -match '(?im)^Transfer-Encoding:' -or $lengths.Count -gt 1 -or
        ($lengths.Count -eq 1 -and $lengths[0].Groups[1].Value -ne [string]$bodyLength) -or
        ($status -eq 204 -and $bodyLength -ne 0)) {
        throw "$Label returned invalid HTTP body framing."
    }
    if ($status -eq 200) {
        try {
            $body = $utf8.GetString($bytes, $bodyOffset, $bodyLength)
            if ($body -notmatch '\A\s*\{') { throw 'Expected a JSON object.' }
            ConvertFrom-Json -InputObject $body
        } catch {
            throw "$Label returned invalid JSON."
        }
    }
}

function Get-Field($Object, [string]$Name) {
    $property = $Object.PSObject.Properties[$Name]
    if ($null -ne $property) { return ,$property.Value }
}

function Test-Name($Value) {
    $Value -is [string] -and ![string]::IsNullOrWhiteSpace($Value) -and $Value -notmatch '[\x00-\x1f\x7f]'
}

function Test-ExactName($Left, [string]$Right) {
    $Left -is [string] -and [string]::Equals($Left, $Right, [StringComparison]::Ordinal)
}

function Get-Mode {
    $state = Invoke-PipeHttp GET '/configs' 'Read mode'
    $mode = Get-Field $state 'mode'
    if ($mode -isnot [string] -or $mode -notmatch '\A(?:rule|global|direct)\z') {
        throw 'The controller returned an unrecognized routing mode.'
    }
    $mode.ToLowerInvariant()
}

function Get-Selection {
    $state = Invoke-PipeHttp GET $selectorEndpoint 'Read Selector'
    $current = Get-Field $state 'now'
    $members = Get-Field $state 'all'
    if (!(Test-ExactName (Get-Field $state 'name') $group) -or (Get-Field $state 'type') -cne 'Selector' -or
        !(Test-Name $current) -or $members -isnot [array] -or
        [array]::IndexOf($members, $selected) -lt 0 -or [array]::IndexOf($members, $current) -lt 0) {
        throw 'The recorded Selector or saved choice is unavailable in the current configuration.'
    }
    $current
}

$writeAttempted = $false
try {
    if (!$RollbackPath) {
        $RollbackPath = Join-Path $env:LOCALAPPDATA 'ClashNodeLab\rollback.json'
    }
    if (!$RuntimeConfig) {
        $RuntimeConfig = Join-Path $env:APPDATA 'io.github.clash-verge-rev.clash-verge-rev\clash-verge.yaml'
    }
    $recordText = Read-LocalText $RollbackPath 'rollback record' (64KB)
    try {
        if ($recordText -notmatch '\A\s*\{') { throw 'Expected a JSON object.' }
        $record = ConvertFrom-Json -InputObject $recordText
    } catch {
        throw 'The rollback record must be a valid JSON object.'
    }
    $savedMode = Get-Field $record 'mode'
    $scope = Get-Field $record 'scope'
    $group = Get-Field $record 'group'
    $selected = Get-Field $record 'selected'
    $hasExpected = $null -ne $record.PSObject.Properties['groupExpected']
    $groupExpected = Get-Field $record 'groupExpected'
    if ($savedMode -isnot [string] -or $savedMode -notmatch '\A(?:rule|global|direct)\z' -or
        !(Test-Name $group) -or !(Test-Name $selected) -or ($hasExpected -and !(Test-Name $groupExpected))) {
        throw 'The rollback record contains a missing or invalid mode, group, selected, or groupExpected field.'
    }
    $savedMode = $savedMode.ToLowerInvariant()
    $selectorEndpoint = '/proxies/' + [System.Uri]::EscapeDataString($group)
    $controllerPipe = Get-ControllerPipe
    $hello = Invoke-PipeHttp GET '/' 'Identify controller'
    if ((Get-Field $hello 'hello') -cne 'mihomo') { throw 'The configured pipe did not identify itself as Mihomo.' }
    $initialMode = Get-Mode
    if ($scope -ceq 'selector' -and $initialMode -cne $savedMode) {
        throw 'Routing mode changed after the recorded Selector switch. Review it in Clash Verge before restoring.'
    }
    $initialSelection = Get-Selection
    $changeSelection = !(Test-ExactName $initialSelection $selected)
    if ($hasExpected -and $changeSelection -and !(Test-ExactName $initialSelection $groupExpected)) {
        throw 'The Selector changed after the recorded switch. Review the current choice in Clash Verge.'
    }

    $changeMode = $initialMode -cne $savedMode
    if (!$changeSelection -and !$changeMode) {
        Write-Output 'The saved Selector choice and mode are already active.'
        return
    }
    $changes = @()
    if ($changeSelection) { $changes += 'Selector choice' }
    if ($changeMode) { $changes += 'routing mode' }
    if (!$PSCmdlet.ShouldProcess('the current local Mihomo core', ('Restore saved ' + ($changes -join ' and ')))) {
        return
    }

    if ($controllerPipe -ine (Get-ControllerPipe) -or (Get-Mode) -cne $initialMode -or
        !(Test-ExactName (Get-Selection) $initialSelection)) {
        throw 'The active controller, Selector, or mode changed during preflight.'
    }
    if ($changeSelection) {
        $writeAttempted = $true
        Invoke-PipeHttp PUT $selectorEndpoint 'Restore Selector' @{ name = $selected }
        if (!(Test-ExactName (Get-Selection) $selected)) { throw 'Selector read-back differs from the saved choice.' }
    }
    if ($changeMode) {
        if ($controllerPipe -ine (Get-ControllerPipe) -or !(Test-ExactName (Get-Selection) $selected) -or
            (Get-Mode) -cne $initialMode) {
            throw 'The active controller, Selector, or mode changed before mode restoration.'
        }
        $writeAttempted = $true
        Invoke-PipeHttp PATCH '/configs' 'Restore mode' @{ mode = $savedMode }
    }
    if ((Get-Mode) -cne $savedMode -or !(Test-ExactName (Get-Selection) $selected)) {
        throw 'Final read-back differs from the rollback record.'
    }
    Write-Output 'Restored and verified the saved Selector choice and routing mode.'
} catch {
    # Platform exception text can expose local paths or configuration labels.
    $message = if ($_.FullyQualifiedErrorId -ceq $_.Exception.Message) {
        $_.Exception.Message
    } else {
        'Recovery failed while reading or validating local state.'
    }
    if ($writeAttempted) {
        $message += ' A write was attempted and may have taken effect. Use -WhatIf to inspect the current state before retrying.'
    }
    Write-Error -Message $message -ErrorAction Continue
    exit 1
}
