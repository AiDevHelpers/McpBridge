using AiDevHelpers.MCP.Core.Accuracy;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Accuracy;

public sealed class AccuracyTestRunnerTests
{
    private static AccuracyTestCase Case(params string[] expected) => new()
    {
        Category = "review",
        Language = "cs",
        SourceFile = "Calc.cs",
        Prompt = "Review it",
        ExpectedPatterns = expected,
        ForbiddenPatterns = ["I cannot"],
    };

    [Fact]
    public void Score_passes_when_every_expected_pattern_matches()
    {
        var result = AccuracyTestRunner.Score(Case(@"\bnull\b", @"\w{10,}"), "This may throw null exceptions.", TimeSpan.FromMilliseconds(5));

        Assert.True(result.Passed);
        Assert.Equal(1.0, result.Score);
        Assert.Empty(result.FailedPatterns);
    }

    [Fact]
    public void Score_fails_and_names_missing_pattern()
    {
        var result = AccuracyTestRunner.Score(Case(@"\bnull\b", @"zzz_absent"), "This may throw null exceptions.", TimeSpan.Zero);

        Assert.False(result.Passed);
        Assert.Equal(0.5, result.Score);
        Assert.Contains(@"zzz_absent", result.FailedPatterns);
    }

    [Fact]
    public void Forbidden_pattern_fails_an_otherwise_complete_answer()
    {
        var result = AccuracyTestRunner.Score(Case(@"\bnull\b"), "I cannot tell, null might appear.", TimeSpan.Zero);

        Assert.False(result.Passed);
        Assert.Contains("I cannot", result.TriggeredForbidden);
    }

    [Fact(Timeout = 60000)]
    public async Task Run_gives_judge_yes_a_bump_on_a_failing_answer()
    {
        var calls = new List<string>();
        Task<string> Model(string prompt, CancellationToken ct)
        {
            calls.Add(prompt);
            return Task.FromResult(prompt.StartsWith("You are a code review judge", StringComparison.Ordinal) ? "YES" : "no idea");
        }

        var report = await AccuracyTestRunner.RunAsync([Case(@"zzz_absent")], "C:/work", "code", Model, CancellationToken.None);

        Assert.Equal(2, calls.Count);
        Assert.Equal(1, report.Total);
        Assert.Equal("YES", report.Results[0].JudgeVerdict);
        Assert.Equal(0.2, report.Results[0].Score, 3);
    }

    [Fact(Timeout = 60000)]
    public async Task Model_error_scores_zero_and_keeps_running()
    {
        Task<string> Model(string prompt, CancellationToken ct) => throw new InvalidOperationException("router down");

        var report = await AccuracyTestRunner.RunAsync([Case(@"x")], "C:/work", "code", Model, CancellationToken.None);

        Assert.Equal(1, report.Total);
        Assert.False(report.Results[0].Passed);
        Assert.Contains("router down", report.Results[0].Notes);
    }

    [Fact(Timeout = 60000)]
    public async Task Report_counts_passes_and_groups_by_category()
    {
        Task<string> Model(string prompt, CancellationToken ct) => Task.FromResult("null exception handling is missing");

        var report = await AccuracyTestRunner.RunAsync([Case(@"\bnull\b"), Case(@"zzz_absent")], "C:/work", "code", Model, CancellationToken.None);

        Assert.Equal(2, report.Total);
        Assert.Equal(1, report.Passed);
        Assert.Equal(0.5, report.PassRate, 3);
        Assert.Equal(2, report.ByCategory["review"].Total);
    }
}
