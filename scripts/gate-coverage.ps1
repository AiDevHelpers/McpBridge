# Gate step: line coverage of the plugin loader, trust, policy and approval code must be at least $Minimum percent. Not elevated.
param([int]$Minimum = 90)

try {
    $root = Split-Path -Parent $PSScriptRoot
    $results = Join-Path $root 'artifacts\coverage'
    if (Test-Path -LiteralPath $results) { Remove-Item -LiteralPath $results -Recurse -Force }

    $runs = @(
        @((Join-Path $root 'src\MCP\Core\tests'), 'FullyQualifiedName~Plugin|FullyQualifiedName~ToolPolicy|FullyQualifiedName~Approval'),
        @((Join-Path $root 'src\Tray\Host\tests'), 'FullyQualifiedName~Plugin|FullyQualifiedName~Policy'),
        @((Join-Path $root 'external\Plugins\AiDevHelpers.Plugins.slnx'), '')
    )
    foreach ($run in $runs) {
        $arguments = @('test', $run[0], '-c', 'Release', '--collect', 'XPlat Code Coverage', '--results-directory', $results)
        if ($run[1]) { $arguments += @('--filter', $run[1]) }
        dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "tests failed: $($run[0])" }
    }

    # A line counts as covered when any test run reached it.
    $guarded = '^(PluginActivator|PluginDiscovery|PluginHost|PluginVerifier|PluginHosting|PluginStore|ToolPolicy|ToolPolicyFilter|PolicyWriter|ApprovalGate|ApprovalScope|Approvals|PluginContracts|ContractHost|ContractConsumer|ContractResolver)\.cs$'
    $files = @{}
    foreach ($report in Get-ChildItem -LiteralPath $results -Recurse -Filter coverage.cobertura.xml) {
        [xml]$xml = Get-Content -LiteralPath $report.FullName -Raw
        foreach ($class in $xml.SelectNodes('//class')) {
            $name = Split-Path $class.filename -Leaf
            if ($name -notmatch $guarded) { continue }
            if (-not $files.ContainsKey($name)) { $files[$name] = @{} }
            foreach ($line in $class.SelectNodes('lines/line')) {
                $files[$name][[int]$line.number] = [bool]$files[$name][[int]$line.number] -or ([int]$line.hits -gt 0)
            }
        }
    }

    $total = 0; $covered = 0
    foreach ($file in $files.GetEnumerator() | Sort-Object Name) {
        $hit = @($file.Value.Values | Where-Object { $_ }).Count
        $total += $file.Value.Count; $covered += $hit
        Write-Host ('{0,-28} {1,4:P0}' -f $file.Name, ($hit / $file.Value.Count))
    }

    if ($total -eq 0) { throw 'no coverage was collected for the guarded files.' }
    $percent = [math]::Floor(1000 * $covered / $total) / 10
    if ($percent -lt $Minimum) { throw "guarded line coverage is $percent percent, under $Minimum." }
    Write-Host "Coverage gate ok: $percent percent."
    exit 0
}
catch {
    Write-Host "Coverage gate failed: $_" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
