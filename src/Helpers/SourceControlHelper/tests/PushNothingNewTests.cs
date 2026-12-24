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

    private sealed class NoUpstreamRunner(string remoteCount) : IGitRunner
    {
        // No upstream is set, as after a plain "git push origin main"; origin/<branch> exists and holds the same commit.
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments switch
            {
                ["rev-list", "--count", var range] when range.Contains("@{u}", StringComparison.Ordinal) => new GitResult(false, 128, "no upstream"),
                ["rev-parse", "--verify", "-q", "refs/remotes/origin/feat/x"] => new GitResult(true, 0, "abc\n"),
                ["rev-list", "--count", "feat/x", "--not", "refs/remotes/origin/feat/x"] => new GitResult(true, 0, remoteCount),
                _ => new GitResult(true, 0, string.Empty),
            });
    }

    [Fact]
    public async Task BranchWithNoUpstreamButNothingNewOnOrigin_IsRefused()
    {
        var service = new SourceControlService(new NoUpstreamRunner("0\n"), new Rules(_repo));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_repo, "push", branch: "feat/x"));
    }

    private sealed class NeverPushedRunner(string commitsNotOnBase) : IGitRunner
    {
        // No upstream and no origin copy: only the comparison with the base branch can show nothing is new.
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments switch
            {
                ["rev-list", "--count", var range] when range.Contains("@{u}", StringComparison.Ordinal) => new GitResult(false, 128, "no upstream"),
                ["rev-parse", "--verify", "-q", "refs/remotes/origin/feat/x"] => new GitResult(false, 1, string.Empty),
                ["rev-list", "--count", "feat/x", "--not", "wip"] => new GitResult(true, 0, commitsNotOnBase),
                _ => new GitResult(true, 0, string.Empty),
            });
    }

    [Fact]
    public async Task NeverPushedBranchWithNothingOnTopOfBase_IsRefused()
    {
        var service = new SourceControlService(new NeverPushedRunner("0\n"), new Rules(_repo));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_repo, "push", branch: "feat/x"));
    }

    [Fact]
    public async Task NeverPushedBranchWithCommitsOnTopOfBase_IsPlanned()
    {
        var service = new SourceControlService(new NeverPushedRunner("2\n"), new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "push", branch: "feat/x");

        Assert.Equal("push", plan.Action);
    }

    private sealed class NoWipRunner(string commitsNotOnMain) : IGitRunner
    {
        // The repo has no wip branch: only a comparison with main can show nothing is new.
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments switch
            {
                ["rev-list", "--count", var range] when range.Contains("@{u}", StringComparison.Ordinal) => new GitResult(false, 128, "no upstream"),
                ["rev-parse", "--verify", "-q", "refs/remotes/origin/feat/x"] => new GitResult(false, 1, string.Empty),
                ["rev-list", "--count", "feat/x", "--not", "wip"] => new GitResult(false, 128, "unknown revision wip"),
                ["rev-list", "--count", "feat/x", "--not", "main"] => new GitResult(true, 0, commitsNotOnMain),
                _ => new GitResult(true, 0, string.Empty),
            });
    }

    [Fact]
    public async Task NeverPushedBranchWithNothingOnTopOfMain_WhenNoWip_IsRefused()
    {
        var service = new SourceControlService(new NoWipRunner("0\n"), new Rules(_repo));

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
