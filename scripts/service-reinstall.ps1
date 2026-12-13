# Reinstalls the MCP service: runs service-uninstall.ps1, then service-install.ps1 from SourceFolder. The tray starts this through a
# direct UAC prompt (not the scripthelper broker), so it runs elevated and checks its own SHA-256 against scripts/service-reinstall.sha256
# before it does anything. A changed script refuses until a reviewed change is pinned with -WritePin.
# Exit codes: 0 done, 1 not elevated, 3 uninstall failed, 4 pin missing or wrong, 5 bad arguments, otherwise the install's exit code.
param(
    [string]$SourceFolder = '',
    [switch]$WritePin
)

$ErrorActionPreference = 'Stop'
function Stop-With([int]$Code, [string]$Message) { [Console]::Error.WriteLine($Message); exit $Code }
$self = Join-Path $PSScriptRoot 'service-reinstall.ps1'
$pinFile = Join-Path $PSScriptRoot 'service-reinstall.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Stop-With 4 'No pin file. Review the script, then run it with -WritePin.' }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Stop-With 4 "service-reinstall.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin." }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Stop-With 1 'refused: reinstalling the service needs an elevated shell.'
}
if ([string]::IsNullOrWhiteSpace($SourceFolder) -or -not (Test-Path -LiteralPath (Join-Path $SourceFolder 'AiDevHelpers.Host.exe'))) {
    Stop-With 5 'refused: -SourceFolder must be the package folder that holds AiDevHelpers.Host.exe.'
}

& (Join-Path $PSScriptRoot 'service-uninstall.ps1')
if ($LASTEXITCODE -ne 0) { Stop-With 3 "failed: uninstall exited $LASTEXITCODE; nothing was installed." }
& (Join-Path $PSScriptRoot 'service-install.ps1') -SourceFolder $SourceFolder
exit $LASTEXITCODE
