using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AiDevHelpers.MCP.Core.Accuracy;

/// <summary>
/// Runs accuracy cases against a model call and scores each reply: the share of expected patterns matched, reduced by
/// forbidden matches. A failing reply gets one model-as-judge check that can add 0.2 when it answers YES.
/// </summary>
internal static class AccuracyTestRunner
{
    /// <summary>A score at or above this passes, provided no forbidden pattern matched.</summary>
    public const double PassThreshold = 0.7;

    private const double JudgeBump = 0.2;

    public static async Task<AccuracyReport> RunAsync(
        IEnumerable<AccuracyTestCase> cases,
        string workspaceRoot,
        string agentType,
        Func<string, CancellationToken, Task<string>> callModel,
        CancellationToken ct)
    {
        var results = new List<AccuracyTestResult>();
        foreach (AccuracyTestCase testCase in cases)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await RunOneAsync(testCase, callModel, ct));
        }

        return new AccuracyReport(workspaceRoot, agentType, DateTime.UtcNow, results);
    }

    private static async Task<AccuracyTestResult> RunOneAsync(
        AccuracyTestCase testCase, Func<string, CancellationToken, Task<string>> callModel, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        string response;
        try
        {
            response = await callModel(testCase.Prompt, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AccuracyTestResult(testCase, "", 0, false, [], [], clock.Elapsed, null, Strings.Format("AccuracyNoteModelError", ex.Message));
        }

        clock.Stop();
        AccuracyTestResult result = Score(testCase, response, clock.Elapsed);
        if (result.Passed)
        {
            return result;
        }

        string? verdict = await JudgeAsync(testCase, response, callModel, ct);
        result = result with { JudgeVerdict = verdict };
        if (verdict != "YES")
        {
            return result;
        }

        double bumped = Math.Min(1.0, result.Score + JudgeBump);
        return result with
        {
            Score = bumped,
            Passed = bumped >= PassThreshold && result.TriggeredForbidden.Count == 0,
            Notes = $"{result.Notes} {Strings.Get("AccuracyNoteJudgeYes")}".Trim(),
        };
    }

    /// <summary>Scores one reply against a case's patterns. Pure; exposed for tests through <see cref="RunAsync"/>.</summary>
    internal static AccuracyTestResult Score(AccuracyTestCase testCase, string response, TimeSpan latency)
    {
        var failed = new List<string>();
        var passed = new List<string>();
        foreach (string pattern in testCase.ExpectedPatterns)
        {
            (Regex.IsMatch(response, pattern, RegexOptions.IgnoreCase) ? passed : failed).Add(pattern);
        }

        var forbidden = testCase.ForbiddenPatterns
            .Where(p => Regex.IsMatch(response, p, RegexOptions.IgnoreCase))
            .ToList();

        int required = testCase.ExpectedPatterns.Count;
        double patternScore = required == 0 ? 1.0 : (double)passed.Count / required;
        double forbiddenRatio = testCase.ForbiddenPatterns.Count == 0
            ? 0.0
            : (double)forbidden.Count / testCase.ForbiddenPatterns.Count;
        double score = patternScore * (1.0 - forbiddenRatio);
        bool didPass = score >= PassThreshold && forbidden.Count == 0;

        string? notes = failed.Count > 0 ? Strings.Format("AccuracyNoteMissing", string.Join(", ", failed)) : null;
        if (forbidden.Count > 0)
        {
            notes = $"{notes} {Strings.Format("AccuracyNoteForbidden", string.Join(", ", forbidden))}".Trim();
        }

        return new AccuracyTestResult(testCase, response, score, didPass, failed, forbidden, latency, null, notes);
    }

    private static async Task<string?> JudgeAsync(
        AccuracyTestCase testCase, string response, Func<string, CancellationToken, Task<string>> callModel, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return "NO";
        }

        string judgePrompt = Strings.Format("AccuracyPromptJudge", testCase.Prompt, response);

        try
        {
            string verdict = (await callModel(judgePrompt, ct)).Trim().ToUpperInvariant();
            return verdict.StartsWith("YES", StringComparison.Ordinal) ? "YES"
                : verdict.StartsWith("NO", StringComparison.Ordinal) ? "NO"
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}
