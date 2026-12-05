#Requires -Version 7
<#
Sets up Script Helper for the installed package, after service-install.ps1 has copied it to %ProgramFiles%\AiDevHelpers: registers that
folder, copies the broker into the admin-only data folder, approves the two service scripts and checks the result. The tray's Install and
Uninstall then run through scripthelper. Runs elevated from the installer and checks its own SHA-256 against scripts/script-helper-install.sha256
first, like the other elevated scripts. Each approval is given with --approved-in-chat: the person's yes is running the installer.
#>
param(
    [string]$Target = (Join-Path $env:ProgramFiles 'AiDevHelpers'),
    [switch]$WritePin
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$self = Join-Path $PSScriptRoot 'script-helper-install.ps1'
$pinFile = Join-Path $PSScriptRoot 'script-helper-install.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "script-helper-install.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'refused: Script Helper setup needs an elevated shell.'
    exit 1
}

$scripthelper = Join-Path $Target 'scripthelper.exe'
$brokerSource = Join-Path $Target 'broker'
if (-not (Test-Path -LiteralPath $scripthelper)) { Write-Error "refused: $scripthelper not found. Run service-install.ps1 first."; exit 2 }
if (-not (Test-Path -LiteralPath $brokerSource)) { Write-Error "refused: $brokerSource not found."; exit 2 }

# Every step is an scripthelper verb and stops the setup on refusal, so the installer log shows the reason. --allow-no-tpm is not passed:
# on a machine without a TPM the registration refuses, and the tray's Install then reports that the scripts are not approved.
& $scripthelper register $Target --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper register failed with $LASTEXITCODE."; exit 5 }

$dataRoot = Join-Path ($env:ProgramData ?? 'C:\ProgramData') 'AiDevHelpers\script-helper'
$installDir = Join-Path $dataRoot 'bin'
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -Path (Join-Path $brokerSource '*') -Destination $installDir -Recurse -Force -ErrorAction Stop

& $scripthelper approve $Target 'service-install.ps1' --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper approve service-install.ps1 failed with $LASTEXITCODE."; exit 5 }
& $scripthelper approve $Target 'service-uninstall.ps1' --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper approve service-uninstall.ps1 failed with $LASTEXITCODE."; exit 5 }

& $scripthelper verify $Target
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper verify: not every script is approved ($LASTEXITCODE)."; exit 5 }

Write-Output "Script Helper set up for $Target."
exit 0
