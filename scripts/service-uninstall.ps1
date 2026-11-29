# Removes the AiDevHelpers Host service and its files under %ProgramFiles%\AiDevHelpers (unit 3). Runs elevated and checks its own SHA-256
# against scripts/service-uninstall.sha256 first, like service-install.ps1. Leaves %ProgramData% alone: logs and approvals stay.
param([switch]$WritePin)

$self = Join-Path $PSScriptRoot 'service-uninstall.ps1'
$pinFile = Join-Path $PSScriptRoot 'service-uninstall.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "service-uninstall.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'refused: removing the service needs an elevated shell.'
    exit 1
}

function Write-ActionResult([bool]$Ok, [string]$Message) {
    try {
        $base = if ($env:ProgramData) { $env:ProgramData } else { 'C:\ProgramData' }
        $dir = Join-Path $base 'AiDevHelpers\tray'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        [pscustomobject]@{ action = 'uninstall'; ok = $Ok; message = $Message; at = (Get-Date).ToUniversalTime().ToString('o') } |
            ConvertTo-Json | Set-Content -LiteralPath (Join-Path $dir 'last-action.json') -Encoding utf8
    }
    catch { Write-Warning "could not write the result file: $_" }
}

$serviceName = 'AiDevHelpers'
if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    & sc.exe stop $serviceName | Out-Null
    Start-Sleep -Seconds 3
    & sc.exe delete $serviceName | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-ActionResult $false "sc.exe delete failed with $LASTEXITCODE."; Write-Error "sc.exe delete failed with $LASTEXITCODE."; exit 5 }
}

# The tray and MCP.Http run from this folder; their files cannot be removed while they run. Stop them first.
Get-Process -Name 'AiDevHelpers.Tray', 'AiDevHelpers.MCP.Http' -ErrorAction SilentlyContinue | Stop-Process -Force

$target = Join-Path $env:ProgramFiles 'AiDevHelpers'

# Script Helper: drop this folder's registration and approvals before the folder goes. The shared broker copy under %ProgramData% stays,
# because other registered projects use it. A refusal is reported but does not stop the uninstall.
$elev = Join-Path $target 'elev.exe'
if (Test-Path -LiteralPath $elev) {
    & $elev unregister $target
    if ($LASTEXITCODE -ne 0) { Write-Warning "elev unregister failed with $LASTEXITCODE; the registration and approvals for $target remain." }
}

# The per-user Run value for the user this script runs as. The tray also removes its own value before it starts this script.
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AiDevHelpers' -ErrorAction SilentlyContinue

if (Test-Path -LiteralPath $target) {
    # The elev client that started this script runs from this folder, so its exe cannot be deleted until it exits.
    Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction SilentlyContinue
    $left = @(Get-ChildItem -LiteralPath $target -Recurse -Force -File -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) {
        $partial = "uninstalled $serviceName; $($left.Count) file(s) in $target are in use and remain: delete the folder after they exit."
        Write-ActionResult $true $partial
        Write-Output $partial
        exit 0
    }

    Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction SilentlyContinue
}

Write-ActionResult $true "uninstalled $serviceName; $target removed."
Write-Output "uninstalled $serviceName; $target removed."
exit 0
