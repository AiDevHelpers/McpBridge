# Repairs an installed AiDevHelpers: checks that the install folder and the service registration are present, then restarts the service.
# Runs elevated, so it checks its own SHA-256 against scripts/service-repair.sha256 before it does anything. A changed script
# refuses until a reviewed change is pinned with -WritePin. Reinstall for anything it cannot repair.
param([switch]$WritePin)

$self = Join-Path $PSScriptRoot 'service-repair.ps1'
$pinFile = Join-Path $PSScriptRoot 'service-repair.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "service-repair.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'refused: repair needs an elevated shell.'
    exit 1
}

$target = Join-Path $env:ProgramFiles 'AiDevHelpers'
$required = 'AiDevHelpers.Host.exe', 'AiDevHelpers.MCP.Http.exe', 'AiDevHelpers.MCP.Shim.exe', 'service-install.ps1', 'service-uninstall.ps1'
$missing = @($required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $target $_)) })
if ($missing.Count -gt 0) {
    Write-Error "refused: missing in ${target}: $($missing -join ', '). Reinstall instead."
    exit 2
}

$service = Get-Service -Name AiDevHelpers -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Error 'refused: the AiDevHelpers service is not registered. Reinstall instead.'
    exit 2
}

Restart-Service -Name AiDevHelpers -Force
(Get-Service -Name AiDevHelpers).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
Write-Output "repaired: service $((Get-Service -Name AiDevHelpers).Status)"
exit 0
