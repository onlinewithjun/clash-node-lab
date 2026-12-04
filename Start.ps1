param(
    [switch]$EnableSwitch,
    [Alias('NoOpen')]
    [switch]$ServiceOnly
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$node = (Get-Command node.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if (!$node) {
    $runtime = Get-AppxPackage -Name 'OpenAI.CodexPrimaryRuntime*' |
        Sort-Object Version -Descending | Select-Object -First 1
    if ($runtime) {
        $node = (Get-ChildItem -LiteralPath (Join-Path $runtime.InstallLocation 'dependencies') -Filter node.exe -File -Recurse |
            Select-Object -First 1).FullName
    }
}
if (!$node) { throw 'Node.js 22 or later is required. Install it or use the Codex bundled runtime.' }
$nodeVersion = & $node --version
if ($nodeVersion -notmatch '^v(\d+)\.' -or [int]$Matches[1] -lt 22) { throw 'Node.js 22 or later is required.' }

$python = $env:CNL_PYTHON
$pythonOptions = @()
if (!$python) {
    $python = (Get-Command py.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if ($python) { $pythonOptions = @('-3') }
}
if (!$python) { throw 'Python 3 is required. Set CNL_PYTHON to the full path of python.exe.' }
$deps = Join-Path $root '.deps'
if (!(Test-Path -LiteralPath (Join-Path $deps 'yaml/__init__.py'))) {
    & $python @pythonOptions -m pip install --disable-pip-version-check --target $deps 'PyYAML==6.0.3'
    if ($LASTEXITCODE -ne 0) { throw 'PyYAML installation failed.' }
}

$options = @()
if ($EnableSwitch) { $options += '--enable-switch' }
if (!$ServiceOnly) { $options += '--open-desktop' }
& $node (Join-Path $root 'server.mjs') @options
exit $LASTEXITCODE
