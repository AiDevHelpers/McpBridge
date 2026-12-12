# Installs the development signing public key and stages a signed package for the installed service to pick up (debug builds only).
# Runs elevated: it writes the admin-only updates folder. It checks its own SHA-256 against scripts/dev-update-stage.sha256 before it does
# anything. Pass -WritePin to pin a reviewed change.
param(
    [switch]$WritePin,
    [string]$KeyDir,
    [string]$PackageDir,
    [string]$Version
)

try {
    $ErrorActionPreference = 'Stop'

    $self = Join-Path $PSScriptRoot 'dev-update-stage.ps1'
    $pinFile = Join-Path $PSScriptRoot 'dev-update-stage.sha256'
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
    if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
    if (-not (Test-Path -LiteralPath $pinFile)) { throw 'No pin file. Review the script, then run it with -WritePin.' }
    $pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
    if ($pinned -ne $actual) { throw "dev-update-stage.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin." }

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'refused: the script writes the admin-only updates folder and needs an elevated shell.'
    }

    $updates = Join-Path $env:ProgramData 'AiDevHelpers\updates'
    $keys = Join-Path $updates 'keys'
    New-Item -ItemType Directory -Path $keys -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $KeyDir 'dev-private.pem') -Destination $keys -Force
    Copy-Item -LiteralPath (Join-Path $KeyDir 'dev-public.key') -Destination $keys -Force
    # Admins and SYSTEM only; the signing key must not be readable by standard users.
    & icacls.exe $keys /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls failed on $keys" }

    $dest = Join-Path $updates $Version
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    Copy-Item -LiteralPath $PackageDir -Destination $dest -Recurse -Force

    Restart-Service -Name AiDevHelpers -Force
    Write-Output "staged $Version in $dest; service restarted"
}
catch {
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
