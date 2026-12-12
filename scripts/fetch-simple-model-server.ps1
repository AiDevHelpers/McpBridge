# Fetches the pinned SimpleModelServer installer for a build and checks its SHA-256 against scripts/simple-model-server.json.
# The installer is not kept in git. A missing or mismatched installer fails the build.
[CmdletBinding()]
param([string]$Destination = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\sms'))

$ErrorActionPreference = 'Stop'
$pin = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'simple-model-server.json') -Raw | ConvertFrom-Json
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$file = Join-Path $Destination $pin.file

if (-not (Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $pin.sha256) {
    Invoke-WebRequest -Uri $pin.url -OutFile $file -UseBasicParsing
}

$actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
if ($actual -ne $pin.sha256) {
    Remove-Item -LiteralPath $file -Force
    throw "SimpleModelServer installer hash $actual does not match the pin $($pin.sha256)."
}

Write-Output $file
