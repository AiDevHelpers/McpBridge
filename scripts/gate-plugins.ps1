# Gate step: every external/Plugins.<Name> submodule must be clean and built against the Plugins commit McpBridge pins (external/Plugins),
# so version skew fails fast; then each one is built with dotnet. Not elevated: no hash pin needed.
param([switch]$NoBuild)

try {
    . (Join-Path $PSScriptRoot 'lib\PluginPins.ps1')
    $root = Split-Path -Parent $PSScriptRoot

    $pinned = (git -C $root ls-tree HEAD external/Plugins) -replace '^\d+ commit ([0-9a-f]+)\s.*$', '$1'
    if ($LASTEXITCODE -ne 0) { throw 'git ls-tree failed.' }
    if ($pinned -notmatch '^[0-9a-f]{40}$') { $pinned = $null }

    $plugins = @()
    foreach ($dir in Get-ChildItem (Join-Path $root 'external') -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'Plugins.?*' }) {
        $nested = (git -C $dir.FullName ls-tree HEAD external/Plugins) -replace '^\d+ commit ([0-9a-f]+)\s.*$', '$1'
        if ($nested -notmatch '^[0-9a-f]{40}$') { $nested = $null }
        $plugins += [pscustomobject]@{
            Name          = $dir.Name
            Dirty         = [bool](git -C $dir.FullName status --porcelain)
            NestedPlugins = $nested
            Path          = $dir.FullName
        }
    }

    $problems = Get-PluginPinProblems -PinnedPlugins $pinned -Plugins $plugins
    if ($problems.Count -gt 0) { throw ($problems -join "`n") }

    if (-not $NoBuild) {
        foreach ($plugin in $plugins) {
            $solution = Get-ChildItem $plugin.Path -Filter '*.slnx' | Select-Object -First 1
            if ($solution) {
                dotnet build $solution.FullName -c Release
                if ($LASTEXITCODE -ne 0) { throw "$($plugin.Name) does not build against the pinned Plugins commit." }
            }
        }
    }

    Write-Host "Plugin gate ok: $($plugins.Count) plugin submodule(s), Plugins pinned at $pinned."
    exit 0
}
catch {
    Write-Host "Plugin gate failed: $_" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
