# Uninstalls SimpleModelServer through its own uninstaller. Runs elevated, so it checks its own SHA-256 against scripts/sms-uninstall.sha256
# before it does anything. A changed script refuses until a reviewed change is pinned with -WritePin.
#   -WritePin   records the current hash as the pin (no elevation needed).
# Exit codes: 0 done (or already not installed), 1 not elevated, 3 failed, 4 pin missing or wrong.
param(
    [switch]$WritePin
)

$ErrorActionPreference = 'Stop'
function Stop-With([int]$Code, [string]$Message) { [Console]::Error.WriteLine($Message); exit $Code }
$self = Join-Path $PSScriptRoot 'sms-uninstall.ps1'
$pinFile = Join-Path $PSScriptRoot 'sms-uninstall.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Stop-With 4 'No pin file. Review the script, then run it with -WritePin.' }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Stop-With 4 "sms-uninstall.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin." }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Stop-With 1 'refused: uninstalling SimpleModelServer needs an elevated shell.'
}

$uninstaller = Join-Path $env:ProgramFiles 'SimpleModelServer\unins000.exe'
if (-not (Test-Path -LiteralPath $uninstaller)) {
    Write-Output 'SimpleModelServer is not installed.'
    exit 0
}

try {
    # Stop the service first so the uninstaller can replace its files; a service that is not installed is skipped.
    if (Get-Service -Name 'SimpleModelServer' -ErrorAction SilentlyContinue) {
        Stop-Service -Name 'SimpleModelServer' -Force -ErrorAction SilentlyContinue
    }
    $process = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    if ($process.ExitCode -ne 0) { Stop-With 3 "failed: the uninstaller exited $($process.ExitCode)." }
    Write-Output 'SimpleModelServer uninstalled.'
    exit 0
}
catch {
    Stop-With 3 "failed: $($_.Exception.Message)"
}
