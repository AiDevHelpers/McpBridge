# Stages a dev build as an update package for the installed AiDevHelpers service. No administrator rights needed.
# Needs enable-dev-updates.ps1 to have been run once as administrator: that turns dev packages on and lets your account write
# to the updates folder. The package is built in a dot-prefixed folder and renamed into place last, so the service never sees
# a half-written one. The service applies it on its next check (or its next start).
#   scripts/stage-aidevhelpers-update.ps1 -PackageDir <full publish of the install folder> -Version 0.1.1
param(
    [Parameter(Mandatory)] [string]$PackageDir,
    [Parameter(Mandatory)] [string]$Version,
    [string]$UpdatesRoot = (Join-Path $env:ProgramData 'AiDevHelpers\updates')
)

$ErrorActionPreference = 'Stop'

try {
    if ($Version -notmatch '^[0-9A-Za-z][0-9A-Za-z.+-]*$') {
        throw "Version '$Version' cannot be used as a folder name."
    }

    $source = (Resolve-Path -LiteralPath $PackageDir).Path.TrimEnd('\')
    if (-not (Test-Path -LiteralPath (Join-Path $source 'AiDevHelpers.Host.exe'))) {
        throw "No AiDevHelpers.Host.exe in $source. Pass a full publish of the install folder."
    }

    $staging = Join-Path $UpdatesRoot ".staging\$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    Copy-Item -Path (Join-Path $source '*') -Destination $staging -Recurse -Force

    # The manifest matches UpdateManifest (camelCase, '/' separators, lowercase hex SHA-256). It is written last: its presence marks the package complete.
    $files = Get-ChildItem -Path $staging -Recurse -File |
        Where-Object { $_.Name -ne 'manifest.json' } |
        Sort-Object FullName |
        ForEach-Object {
            [ordered]@{
                path   = $_.FullName.Substring($staging.Length + 1).Replace('\', '/')
                sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash.ToLowerInvariant()
                size   = $_.Length
            }
        }
    $manifest = [ordered]@{ version = $Version; files = @($files) } | ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText((Join-Path $staging 'manifest.json'), $manifest, (New-Object Text.UTF8Encoding($false)))

    $final = Join-Path $UpdatesRoot $Version
    if (Test-Path -LiteralPath $final) {
        Remove-Item -LiteralPath $final -Recurse -Force
    }
    Move-Item -LiteralPath $staging -Destination $final
    $stagingRoot = Join-Path $UpdatesRoot '.staging'
    if ((Test-Path -LiteralPath $stagingRoot) -and -not (Get-ChildItem -LiteralPath $stagingRoot -Force)) {
        Remove-Item -LiteralPath $stagingRoot
    }

    Write-Host "Staged $Version at $final. The service applies it on its next check." -ForegroundColor Green
}
catch {
    Write-Host "!!! $($_.Exception.Message)" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
