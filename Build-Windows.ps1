$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw '.NET Framework C# compiler was not found.' }
$sources = Get-ChildItem -LiteralPath (Join-Path $root 'desktop') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
$manifest = Join-Path $root 'desktop/app.manifest'
$icon = Join-Path $root 'desktop/app.ico'
$output = Join-Path $root 'ClashNodeLab.exe'
$iconArg = @()
if (Test-Path -LiteralPath $icon) { $iconArg = @("/win32icon:$icon") }
& $compiler '/nologo' '/target:winexe' '/langversion:5' '/optimize+' '/codepage:65001' "/out:$output" "/win32manifest:$manifest" @iconArg '/r:System.dll' '/r:System.Core.dll' '/r:System.Drawing.dll' '/r:System.Windows.Forms.dll' '/r:System.Web.Extensions.dll' '/r:System.Net.Http.dll' @sources
if ($LASTEXITCODE -ne 0) { throw "Desktop build failed ($LASTEXITCODE)." }
Get-Item -LiteralPath $output
