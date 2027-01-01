# Builds the sample plugins' zips for the tests, against Plugins packages packed from the submodule. Nothing is published.
# Drop the packing once a Plugins release holds contracts, and download it as the sample's own script does.
param(
    [string]$Configuration = 'Release',
    [string]$OutputDir,
    [switch]$NoPause
)

try {
    $ErrorActionPreference = 'Stop'
    if (-not $OutputDir) { throw '-OutputDir is required.' }
    $root = Split-Path -Parent $PSScriptRoot
    $sample = Join-Path $root 'external\PluginSample'
    $packed = Join-Path $root 'artifacts\plugin-packages'
    if (Test-Path -LiteralPath $packed) { Remove-Item -LiteralPath $packed -Recurse -Force }

    foreach ($name in 'Abstractions', 'Approvals', 'Loader', 'Sdk', 'Testing') {
        dotnet pack (Join-Path $root "external\Plugins\src\AiDevHelpers.Plugins.$name") -c $Configuration -o $packed --nologo -v:q
        if ($LASTEXITCODE -ne 0) { throw "pack failed: $name" }
    }

    $package = @(Get-ChildItem -LiteralPath $packed -Filter 'AiDevHelpers.Plugins.Abstractions.*.nupkg')[0].Name
    $version = $package -replace '^AiDevHelpers\.Plugins\.Abstractions\.|\.nupkg$', ''
    Copy-Item (Join-Path $packed '*.nupkg') (Join-Path $sample 'feed') -Force

    # Building a sample plugin stages it and writes its zip.
    $zips = [IO.Path]::GetFullPath($OutputDir, (Get-Location).Path)
    foreach ($project in 'Notes.Core', 'NotesReport.Core', 'Cookbook.Core') {
        dotnet build (Join-Path $sample "src\$project") -c $Configuration --nologo -v:q "-p:AiDevHelpersPluginsVersion=$version" "-p:PluginPackageDir=$zips"
        if ($LASTEXITCODE -ne 0) { throw "build failed: $project" }
    }
    exit 0
}
catch {
    Write-Host "pack-sample-plugins failed: $($_.Exception.Message)"
    if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null }
    exit 1
}
