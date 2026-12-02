# One-time administrator step for dev updates to the installed AiDevHelpers service. It:
#   1. writes appsettings.Updates.json beside the Host: AllowDevPackages true and the developer's SID;
#   2. grants that SID Modify on the updates folder, so stage-aidevhelpers-update.ps1 needs no UAC;
#   3. sets failureflag 1 on the service, so the apply's exit code restarts it.
# -Disable removes the config file and the grant. The shipped installer never writes the config file.
# Runs elevated, so it checks its own SHA-256 against scripts/enable-dev-updates.sha256 before it does anything.
# A changed script refuses until a reviewed change is pinned with -WritePin.
param(
    [string]$DevSid,
    [switch]$Disable,
    [switch]$WritePin
)

$ErrorActionPreference = 'Stop'

$self = Join-Path $PSScriptRoot 'enable-dev-updates.ps1'
$pinFile = Join-Path $PSScriptRoot 'enable-dev-updates.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "enable-dev-updates.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'refused: this step needs an elevated shell.'
    }

    $installDir = Join-Path $env:ProgramFiles 'AiDevHelpers'
    if (-not (Test-Path -LiteralPath (Join-Path $installDir 'AiDevHelpers.Host.exe'))) {
        throw "AiDevHelpers is not installed at $installDir."
    }

    $updatesRoot = Join-Path $env:ProgramData 'AiDevHelpers\updates'
    $configPath = Join-Path $installDir 'appsettings.Updates.json'

    if ($Disable) {
        if (Test-Path -LiteralPath $configPath) { Remove-Item -LiteralPath $configPath -Force }
        if (Test-Path -LiteralPath $updatesRoot) {
            # Re-lock the folder: SYSTEM and Administrators write, users read. The Host re-applies the same lock on its next start.
            & icacls $updatesRoot /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
        }
        Write-Host 'Dev updates are off. The config file is removed and the updates folder is locked again.' -ForegroundColor Green
        exit 0
    }

    if (-not $DevSid) {
        $DevSid = $identity.User.Value
    }
    if ($DevSid -notmatch '^S-1-5-21-[0-9-]+$') {
        throw "'$DevSid' is not a domain or local user SID."
    }

    $config = [ordered]@{ Updates = [ordered]@{ AllowDevPackages = $true; DevWriterSid = $DevSid } } | ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText($configPath, $config, (New-Object Text.UTF8Encoding($false)))

    New-Item -ItemType Directory -Path $updatesRoot -Force | Out-Null
    & icacls $updatesRoot /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' "*${DevSid}:(OI)(CI)M" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls failed with $LASTEXITCODE." }

    & sc.exe failureflag AiDevHelpers 1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe failureflag failed with $LASTEXITCODE." }

    Write-Host "Dev updates are on for $DevSid. Restart the AiDevHelpers service once so the Host reads the config." -ForegroundColor Green
}
catch {
    Write-Host "!!! $($_.Exception.Message)" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
