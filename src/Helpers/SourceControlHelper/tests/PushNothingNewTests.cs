using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A push of an explicit branch with nothing ahead of its upstream is refused, as a push with no branch already is.</summary>
public sealed class PushNothingNewTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "pnn-" + Guid.NewGuid().ToString("N"));

    public PushNothingNewTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    private sealed class CountRunner(string count) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments.Any(a => a.Contains("..", StringComparison.Ordinal))
                ? new GitResult(true, 0, count)
                : new GitResult(true, 0, string.Empty));
    }

    private sealed class Rules(string repo) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) => (repo, new EffectiveRules(RepoRules.Empty, null));
    }

    [Fact]
    public async Task ExplicitBranchWithNothingNew_IsRefused()
    {
        var service = new SourceControlService(new CountRunner("0\n"), new Rules(_repo));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_repo, "push", branch: "feat/x"));
    }

    [Fact]
    public async Task ExplicitBranchWithCommits_IsPlanned()
    {
        var service = new SourceControlService(new CountRunner("2\n"), new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "push", branch: "feat/x");

        Assert.Equal("push", plan.Action);
    }
}
