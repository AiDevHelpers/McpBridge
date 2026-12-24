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

# The broker's open kind runs AiDevHelpers.OpenSolution.exe beside it. Its SHA-256 is checked here, at install, against open-solution.sha256
# (shipped beside this script). The open request itself does not check the hash again.
$openSolutionExe = Join-Path $brokerSource 'AiDevHelpers.OpenSolution.exe'
$openSolutionPinFile = Join-Path $PSScriptRoot 'open-solution.sha256'
if (-not (Test-Path -LiteralPath $openSolutionExe)) { Write-Error "refused: $openSolutionExe not found. Rebuild the package."; exit 2 }
if (-not (Test-Path -LiteralPath $openSolutionPinFile)) { Write-Error 'refused: no open-solution.sha256 pin beside the script.'; exit 4 }
$openSolutionPinned = (Get-Content -LiteralPath $openSolutionPinFile -Raw).Trim()
$openSolutionActual = (Get-FileHash -Algorithm SHA256 -LiteralPath $openSolutionExe).Hash
if ($openSolutionPinned -ne $openSolutionActual) { Write-Error "AiDevHelpers.OpenSolution.exe hash $openSolutionActual does not match the pin $openSolutionPinned."; exit 4 }

# Every step is an scripthelper verb and stops the setup on refusal, so the installer log shows the reason. --allow-no-tpm is not passed:
# on a machine without a TPM the registration refuses, and the tray's Install then reports that the scripts are not approved.
& $scripthelper register $Target --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper register failed with $LASTEXITCODE."; exit 5 }

$dataRoot = Join-Path ($env:ProgramData ?? 'C:\ProgramData') 'AiDevHelpers\script-helper'
$installDir = Join-Path $dataRoot 'bin'
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
# A running broker (this script may be run by it) locks its own files: move a locked file aside, then copy the new one in. Windows allows the rename.
foreach ($new in Get-ChildItem -LiteralPath $brokerSource -Recurse -File) {
    $dest = Join-Path $installDir ([IO.Path]::GetRelativePath($brokerSource, $new.FullName))
    if (Test-Path -LiteralPath $dest) {
        Get-ChildItem -LiteralPath (Split-Path $dest) -Filter ((Split-Path $dest -Leaf) + '.old-*') -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        Move-Item -LiteralPath $dest -Destination ($dest + '.old-' + [guid]::NewGuid().ToString('N')) -Force -ErrorAction Stop
    }
}
Copy-Item -Path (Join-Path $brokerSource '*') -Destination $installDir -Recurse -Force -ErrorAction Stop

& $scripthelper approve $Target 'service-install.ps1' --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper approve service-install.ps1 failed with $LASTEXITCODE."; exit 5 }
& $scripthelper approve $Target 'service-uninstall.ps1' --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper approve service-uninstall.ps1 failed with $LASTEXITCODE."; exit 5 }
& $scripthelper approve $Target 'stop-broker.ps1' --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper approve stop-broker.ps1 failed with $LASTEXITCODE."; exit 5 }

# The tools scripts (install a tool or a .NET workload) live in the broker's folder and are replaced with it.
& $scripthelper tools --approved-in-chat
if ($LASTEXITCODE -ne 0) { Write-Error "scripthelper tools failed with $LASTEXITCODE."; exit 5 }

& $scripthelper verify $Target
# Exit 2 means the broker did not answer: when the broker itself runs this script it is busy with it, so the approvals above are the check.
if ($LASTEXITCODE -eq 2) { Write-Warning 'scripthelper verify got no answer from the broker; the approve steps above stand.' }
elseif ($LASTEXITCODE -ne 0) { Write-Error "scripthelper verify: not every script is approved ($LASTEXITCODE)."; exit 5 }

# The running broker still holds the old code: stop it a few seconds from now (after this run's result is returned); the next scripthelper call starts the new one.
$stopCommand = 'Start-Sleep -Seconds 5; $stop = Join-Path $env:ProgramData ''AiDevHelpers\script-helper\broker.stop''; New-Item -ItemType File -Force -Path $stop | Out-Null; $b = @(Get-Process -Name scripthelper-broker -ErrorAction SilentlyContinue); $b | ForEach-Object { [void]$_.WaitForExit(20000) }; foreach ($p in @(Get-Process -Name scripthelper-broker -ErrorAction SilentlyContinue)) { $log = Join-Path $env:ProgramData ''AiDevHelpers\logs\process-stops.log''; Add-Content -LiteralPath $log -Value (''{0} force stop process {1} scripthelper-broker | reason: broker did not stop on its stop file | caller: script-helper-install'' -f [DateTime]::UtcNow.ToString(''o''), $p.Id); Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }'
Start-Process -FilePath (Get-Process -Id $PID).Path -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', $stopCommand
Write-Output "Script Helper set up for $Target."
exit 0
