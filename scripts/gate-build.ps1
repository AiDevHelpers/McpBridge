# Builds AiDevHelpers.slnx with Visual Studio's MSBuild, as CI does. dotnet build cannot build the VSIX project.
# npm steps are skipped here: the full gate runs them as their own steps.
# The running AiDevHelpers.MCP servers from this repo lock their output files. The gate never stops them:
# it refuses to build while any is running and lists their pids, so the person closes them.
param([string]$Configuration = 'Release')

try {
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'Visual Studio MSBuild.exe was not found.' }

$root = Split-Path -Parent $PSScriptRoot

$running = @()
foreach ($server in Get-Process -Name 'AiDevHelpers.MCP' -ErrorAction SilentlyContinue) {
    $path = $server.Path
    if ($path -and $path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { $running += $server.Id }
}
if ($running.Count -gt 0) { throw "Running repo MCP servers lock the build output. Close them yourself, then run the gate again. Pids: $($running -join ', ')" }

& $msbuild (Join-Path $root 'AiDevHelpers.slnx') /restore /t:Build "/p:Configuration=$Configuration" /p:SkipNpm=true /m /v:minimal
$code = $LASTEXITCODE
if ($stopped.Count -gt 0) { Write-Host 'Reconnect the aidevtools MCP server with /mcp.' }
exit $code
} catch {
    Write-Host "Build script failed: $_" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
