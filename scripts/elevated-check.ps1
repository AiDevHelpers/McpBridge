#Requires -Version 7
# Harmless check that a script ran through the Script Helper broker with administrator rights. Prints who it ran as and exits 0.
param([switch]$WritePin)

try {
    $ErrorActionPreference = 'Stop'

    # The script runs with administrator rights, so it refuses to run unless its hash matches the pin committed in scripts/elevated-check.sha256.
    # To accept a reviewed change, run this script once with -WritePin and commit the pin.
    $self = Join-Path $PSScriptRoot 'elevated-check.ps1'
    $pinFile = Join-Path $PSScriptRoot 'elevated-check.sha256'
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
    if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
    if (-not (Test-Path -LiteralPath $pinFile)) { throw 'No pin file. Run with -WritePin after review.' }
    $pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
    if ($pinned -ne $actual) { throw "elevated-check.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin." }

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $elevated = ([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Write-Output "ran as $($identity.Name); elevated: $elevated"
    exit 0
}
catch {
    Write-Error $_
    Read-Host 'Press Enter to close'
    exit 1
}
