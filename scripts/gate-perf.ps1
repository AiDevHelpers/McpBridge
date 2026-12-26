# Gate step: the plugin benchmarks must stay inside their budgets and within 20 percent of the committed baseline. Not elevated.
# -UpdateBaseline writes the measured means to the baseline after a reviewed change or on a new machine.
param([switch]$UpdateBaseline)

try {
    $root = Split-Path -Parent $PSScriptRoot
    $project = Join-Path $root 'src\MCP\Core\perf'
    $baselineFile = Join-Path $project 'baseline.json'
    $artifacts = Join-Path $root 'artifacts\perf'
    # Mean time budgets in nanoseconds: the plan allows 0.2 ms of host overhead per call and 1 s of startup per plugin.
    $budgets = @{ PolicyDecisionAt2000Tools = 200000; LoadOnePlugin = 1000000000 }

    # BenchmarkDotNet looks for the project under the current folder.
    Push-Location -LiteralPath $project
    try { dotnet run --project $project -c Release -- --filter '*' --job short --exporters json --artifacts $artifacts }
    finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw 'the benchmarks failed.' }

    $report = Get-ChildItem -LiteralPath (Join-Path $artifacts 'results') -Filter '*-report-full-compressed.json' | Select-Object -First 1
    if (-not $report) { throw 'no benchmark report was written.' }
    $means = @{}
    foreach ($b in (Get-Content -LiteralPath $report.FullName -Raw | ConvertFrom-Json).Benchmarks) {
        if ($b.Statistics.Mean -gt 0) { $means[$b.Method] = [math]::Round($b.Statistics.Mean, 1) }
    }

    $problems = @()
    foreach ($name in $budgets.Keys) {
        if (-not $means.ContainsKey($name)) { $problems += "$name was not measured."; continue }
        if ($means[$name] -gt $budgets[$name]) { $problems += "$name takes $($means[$name]) ns, over its budget of $($budgets[$name]) ns." }
    }

    if ($UpdateBaseline -and $problems.Count -eq 0) {
        $means | ConvertTo-Json | Set-Content -LiteralPath $baselineFile -Encoding utf8NoBOM
    }
    elseif (-not $UpdateBaseline) {
        $baseline = Get-Content -LiteralPath $baselineFile -Raw | ConvertFrom-Json
        foreach ($name in $budgets.Keys) {
            $before = $baseline.$name
            if ($before -and $means[$name] -gt $before * 1.2) { $problems += "$name went from $before ns to $($means[$name]) ns, more than 20 percent." }
        }
    }

    foreach ($name in $means.Keys) { Write-Host "$name $($means[$name]) ns" }
    if ($problems.Count -gt 0) { throw ($problems -join "`n") }
    Write-Host 'Perf gate ok.'
    exit 0
}
catch {
    Write-Host "Perf gate failed: $_" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
