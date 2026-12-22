using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>The publish runner: runs steps in order and stops at the first failure, reporting what stayed done.</summary>
public sealed class SubmodulePublishRunnerTests
{
    private sealed class ScriptedGit(string failOn) : IGitRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var line = workingDirectory + "|" + string.Join(' ', arguments);
            Calls.Add(line);
            var ok = !arguments[0].Equals(failOn, StringComparison.Ordinal);
            return Task.FromResult(new GitResult(ok, ok ? 0 : 1, ok ? string.Empty : "rejected"));
        }
    }

    [Fact]
    public async Task AllStepsRunInOrderWhenNothingFails()
    {
        var steps = SubmodulePublishPlanner.Plan("S:/sub", "S:/super", "feat/x", "external/sub", "m");
        var git = new ScriptedGit("none");

        var report = await SubmodulePublishRunner.RunAsync(git, steps);

        Assert.True(report.Succeeded);
        Assert.Equal(steps.Count, report.Completed.Count);
        Assert.Equal(steps.Count, git.Calls.Count);
    }

    [Fact]
    public async Task RejectedPushStopsTheChainAndKeepsEarlierStepsReported()
    {
        var steps = SubmodulePublishPlanner.Plan("S:/sub", "S:/super", "feat/x", "external/sub", "m");
        var git = new ScriptedGit("push");

        var report = await SubmodulePublishRunner.RunAsync(git, steps);

        Assert.False(report.Succeeded);
        Assert.Equal("push", report.Failed!.Arguments[0]);
        Assert.Equal("rejected", report.FailureOutput);
        Assert.Equal(4, report.Completed.Count);
        Assert.DoesNotContain(git.Calls, c => c.StartsWith("S:/super|", StringComparison.Ordinal));
    }
}
