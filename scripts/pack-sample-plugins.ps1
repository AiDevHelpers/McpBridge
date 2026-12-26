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

    foreach ($name in 'Abstractions', 'Approvals', 'Loader', 'Testing') {
        dotnet pack (Join-Path $root "external\Plugins\src\AiDevHelpers.Plugins.$name") -c $Configuration -o $packed --nologo -v:q
        if ($LASTEXITCODE -ne 0) { throw "pack failed: $name" }
    }

    $package = @(Get-ChildItem -LiteralPath $packed -Filter 'AiDevHelpers.Plugins.Abstractions.*.nupkg')[0].Name
    $version = $package -replace '^AiDevHelpers\.Plugins\.Abstractions\.|\.nupkg$', ''
    Copy-Item (Join-Path $packed '*.nupkg') (Join-Path $sample 'feed') -Force

    foreach ($plugin in @{ Project = 'Notes.Core'; Version = '1.1.0' }, @{ Project = 'NotesReport.Core'; Version = '1.0.0' }) {
        $folder = Join-Path $sample "src\$($plugin.Project)"
        dotnet build $folder -c $Configuration --nologo -v:q "-p:AiDevHelpersPluginsVersion=$version"
        if ($LASTEXITCODE -ne 0) { throw "build failed: $($plugin.Project)" }
        & (Join-Path $sample 'scripts\pack-plugin.ps1') -PluginFolder $folder -BuildOutput (Join-Path $folder "bin\$Configuration\net10.0") -Version $plugin.Version -OutputDir $OutputDir -NoPause
        if ($LASTEXITCODE -ne 0) { throw "zip failed: $($plugin.Project)" }
    }
    exit 0
}
catch {
    Write-Host "pack-sample-plugins failed: $($_.Exception.Message)"
    if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null }
    exit 1
}
