# Stops the elevation broker by writing its stop file. The broker deletes the file as it exits, so this waits for that and reports
# the result. Runs elevated through the package's elevated list and checks its own SHA-256 against scripts/stop-broker.sha256 first,
# like service-uninstall.ps1. It uses the default Script Helper data root (%ProgramData%\AiDevHelpers\script-helper).
param([switch]$WritePin)

$self = Join-Path $PSScriptRoot 'stop-broker.ps1'
$pinFile = Join-Path $PSScriptRoot 'stop-broker.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "stop-broker.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin = ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Write-Error 'stop-broker.ps1 must run elevated.'; exit 5 }

$dataRoot = Join-Path $env:ProgramData 'AiDevHelpers\script-helper'
$stop = Join-Path $dataRoot 'broker.stop'
$heartbeat = Join-Path $dataRoot 'broker-heartbeat.json'
if (-not (Test-Path -LiteralPath $heartbeat)) { Write-Output 'The broker is not running.'; exit 0 }

Set-Content -LiteralPath $stop -Value 'stop' -Encoding ascii
$deadline = (Get-Date).AddSeconds(15)
while ((Test-Path -LiteralPath $stop) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
if (Test-Path -LiteralPath $stop) {
    Remove-Item -LiteralPath $stop -Force -ErrorAction SilentlyContinue
    Write-Error 'The broker did not stop within 15 seconds.'
    exit 1
}
Write-Output 'Broker stopped.'
exit 0
