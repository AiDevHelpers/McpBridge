BeforeAll {
    . (Join-Path $PSScriptRoot '..\lib\PluginPins.ps1')
    $script:Text = Get-Content (Join-Path $PSScriptRoot '..\gate-plugins.ps1') -Raw
    function New-Plugin($name, $nested, $dirty = $false) { [pscustomobject]@{ Name = $name; Dirty = $dirty; NestedPlugins = $nested } }
}

Describe 'Get-PluginPinProblems' {
    It 'passes when every plugin is built against the pinned Plugins commit' {
        Get-PluginPinProblems -PinnedPlugins 'a1' -Plugins @((New-Plugin 'Plugins.A' 'a1'), (New-Plugin 'Plugins.B' 'a1')) | Should -BeNullOrEmpty
    }
    It 'passes with no plugin submodules' {
        Get-PluginPinProblems -PinnedPlugins 'a1' -Plugins @() | Should -BeNullOrEmpty
    }
    It 'fails a plugin built against another Plugins commit (version skew)' {
        $p = @(Get-PluginPinProblems -PinnedPlugins 'a1' -Plugins @((New-Plugin 'Plugins.A' 'zz')))
        $p | Should -HaveCount 1
        $p[0] | Should -Match 'Plugins.A is built against Plugins zz but McpBridge pins a1'
    }
    It 'fails a dirty plugin submodule' {
        Get-PluginPinProblems -PinnedPlugins 'a1' -Plugins @((New-Plugin 'Plugins.A' 'a1' $true)) | Should -Match 'uncommitted'
    }
    It 'fails when Plugins is not pinned but plugins exist' {
        Get-PluginPinProblems -PinnedPlugins $null -Plugins @((New-Plugin 'Plugins.A' 'a1')) | Should -Match 'not pinned'
    }
    It 'fails a plugin with no nested Plugins submodule' {
        Get-PluginPinProblems -PinnedPlugins 'a1' -Plugins @((New-Plugin 'Plugins.A' $null)) | Should -Match 'no external/Plugins'
    }
}

Describe 'gate-plugins.ps1 shape' {
    It 'is one try/catch that waits for Enter only in the catch, and does not elevate' {
        ([regex]::Matches($script:Text, 'Read-Host')).Count | Should -Be 1
        $script:Text | Should -Match '(?s)catch\s*\{.*Read-Host.*exit 1'
        $script:Text | Should -Not -Match 'RunAs|-Verb'
    }
}
