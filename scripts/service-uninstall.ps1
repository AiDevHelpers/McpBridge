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
$libFile = Join-Path $PSScriptRoot 'lib\stop-process.ps1'
$libPin = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'lib\stop-process.sha256') -Raw).Trim()
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $libFile).Hash -ne $libPin) { Write-Error 'lib\stop-process.ps1 does not match its pin. Review the change, then re-pin.'; exit 4 }
. (Join-Path $PSScriptRoot 'lib\stop-process.ps1')
$stale = @(Get-Process -Name 'AiDevHelpers.Tray', 'AiDevHelpers.MCP.Http' -ErrorAction SilentlyContinue)
if ($stale.Count -gt 0) { Stop-AiDevProcess -Process $stale -Reason 'uninstall: their files must be free to remove' }

$target = Join-Path $env:ProgramFiles 'AiDevHelpers'

# The per-user Run value for the user this script runs as. The tray also removes its own value before it starts this script.
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AiDevHelpers' -ErrorAction SilentlyContinue

if (Test-Path -LiteralPath $target) {
    # A file still open in this folder cannot be deleted until it closes.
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
