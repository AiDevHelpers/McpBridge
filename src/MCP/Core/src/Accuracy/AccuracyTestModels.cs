namespace AiDevHelpers.MCP.Core.Accuracy;

/// <summary>One accuracy check: a prompt cut from workspace code, with regex patterns the reply must and must not match.</summary>
internal sealed class AccuracyTestCase
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>Agent type this check exercises: code, debug or planning.</summary>
    public string AgentType { get; init; } = "code";

    /// <summary>completion, review or docstring.</summary>
    public string Category { get; init; } = "completion";

    public string Prompt { get; init; } = "";

    /// <summary>Workspace-relative path of the file the check came from.</summary>
    public string SourceFile { get; init; } = "";

    /// <summary>cs or ts.</summary>
    public string Language { get; init; } = "";

    public IReadOnlyList<string> ExpectedPatterns { get; init; } = [];

    public IReadOnlyList<string> ForbiddenPatterns { get; init; } = [];
}

/// <summary>Outcome of one <see cref="AccuracyTestCase" />.</summary>
internal sealed record AccuracyTestResult(
    AccuracyTestCase Case,
    string Response,
    double Score,
    bool Passed,
    IReadOnlyList<string> FailedPatterns,
    IReadOnlyList<string> TriggeredForbidden,
    TimeSpan Latency,
    string? JudgeVerdict,
    string? Notes);

internal sealed record AccuracyCategoryStats(int Total, int Passed, double AvgScore);

/// <summary>Aggregated results of one accuracy run.</summary>
internal sealed record AccuracyReport(
    string WorkspaceRoot,
    string AgentType,
    DateTime GeneratedAt,
    IReadOnlyList<AccuracyTestResult> Results)
{
    public int Total => Results.Count;

    public int Passed => Results.Count(r => r.Passed);

    public double PassRate => Total == 0 ? 0 : (double)Passed / Total;

    public double AverageScore => Total == 0 ? 0 : Results.Average(r => r.Score);

    public TimeSpan AverageLatency =>
        Total == 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Results.Average(r => r.Latency.TotalMilliseconds));

    public IReadOnlyDictionary<string, AccuracyCategoryStats> ByCategory =>
        Results.GroupBy(r => r.Case.Category).ToDictionary(
            g => g.Key,
            g => new AccuracyCategoryStats(g.Count(), g.Count(r => r.Passed), g.Average(r => r.Score)));

    /// <summary>Expected patterns that most often went missing, most frequent first.</summary>
    public IReadOnlyList<KeyValuePair<string, int>> CommonFailures =>
        Results.SelectMany(r => r.FailedPatterns)
            .GroupBy(p => p)
            .Select(g => new KeyValuePair<string, int>(g.Key, g.Count()))
            .OrderByDescending(kv => kv.Value)
            .ToList();
}
