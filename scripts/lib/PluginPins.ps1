# Pure helpers for gate-plugins.ps1 (no git, no disk) so they can be tested with fixtures.

# Returns one message per problem; an empty result means every plugin submodule is built against the Plugins commit McpBridge pins.
#   $PinnedPlugins: the commit McpBridge pins for external/Plugins (null when the submodule is missing).
#   $Plugins:       one entry per external/Plugins.<Name> submodule: Name, Dirty (bool), NestedPlugins (the commit of its own external/Plugins).
function Get-PluginPinProblems {
    param([string]$PinnedPlugins, [object[]]$Plugins)
    $problems = @()
    if ($Plugins.Count -gt 0 -and -not $PinnedPlugins) {
        $problems += 'external/Plugins is not pinned but plugin submodules exist.'
    }
    foreach ($plugin in $Plugins) {
        if ($plugin.Dirty) { $problems += "$($plugin.Name) has uncommitted changes." }
        if (-not $plugin.NestedPlugins) { $problems += "$($plugin.Name) has no external/Plugins submodule." }
        elseif ($PinnedPlugins -and $plugin.NestedPlugins -ne $PinnedPlugins) {
            $problems += "$($plugin.Name) is built against Plugins $($plugin.NestedPlugins) but McpBridge pins $PinnedPlugins."
        }
    }
    return $problems
}
