# Sets BrokerAtLogon in HKLM\SOFTWARE\AiDevHelpers: 1 = the tray asks for elevation once per tray start (admin accounts only), 0 = it does not
# (absent counts as 0). The tray runs this through a direct UAC launch, not scripthelper, so it needs no approval. It checks its own SHA-256
# against scripts/set-broker-at-logon.sha256 first, like service-uninstall.ps1. -Value is checked before the admin check, so a bad value
# never reaches the registry.
param([switch]$WritePin, [string]$Value)

$self = Join-Path $PSScriptRoot 'set-broker-at-logon.ps1'
$pinFile = Join-Path $PSScriptRoot 'set-broker-at-logon.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "set-broker-at-logon.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

if ($Value -notin '0', '1') { Write-Error "refused: -Value must be 0 or 1, not '$Value'."; exit 2 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'refused: setting BrokerAtLogon needs an elevated shell.'
    exit 1
}

try {
    $key = 'HKLM:\SOFTWARE\AiDevHelpers'
    New-Item -Path $key -Force | Out-Null
    Set-ItemProperty -LiteralPath $key -Name 'BrokerAtLogon' -Value ([int]$Value) -Type DWord
    Write-Output "BrokerAtLogon set to $Value."
    exit 0
}
catch {
    Write-Error "could not write BrokerAtLogon: $($_.Exception.Message)"
    exit 3
}
