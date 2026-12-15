using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A push of the base branch: refused with the choices when it has no upstream, and High approval when it does.</summary>
public sealed class BasePushTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "bpush-" + Guid.NewGuid().ToString("N"));

    public BasePushTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    private sealed class Runner(string repo, bool hasUpstream) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            if (arguments.Any(a => a.Contains("..", StringComparison.Ordinal)))
            {
                return Task.FromResult(new GitResult(true, 0, "1\n"));
            }

            if (arguments.Any(a => a.Contains("@{u}", StringComparison.Ordinal)))
            {
                return Task.FromResult(hasUpstream ? new GitResult(true, 0, "0\n") : new GitResult(false, 128, string.Empty));
            }

            if (arguments.Count >= 2 && arguments[0] == "worktree" && arguments[1] == "list")
            {
                return Task.FromResult(new GitResult(true, 0, $"worktree {repo}\nbranch refs/heads/main\n\n"));
            }

            return Task.FromResult(new GitResult(true, 0, string.Empty));
        }
    }

    private sealed class Rules(string repo) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) => (repo, new EffectiveRules(RepoRules.Empty, null));
    }

    [Fact]
    public async Task PushingTheBaseBranchWithNoUpstream_NeedsHighApproval()
    {
        var service = new SourceControlService(new Runner(_repo, hasUpstream: false), new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "push", branch: "main");

        Assert.True(plan.RequiresHigh);
    }

    [Fact]
    public async Task PushingTheBaseBranchWithAnUpstream_NeedsHighApproval()
    {
        var service = new SourceControlService(new Runner(_repo, hasUpstream: true), new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "push", branch: "main");

        Assert.True(plan.RequiresHigh);
    }

    [Fact]
    public async Task PushingAWorkBranch_IsNotHigh()
    {
        var service = new SourceControlService(new Runner(_repo, hasUpstream: false), new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "push", branch: "feat/x");

        Assert.False(plan.RequiresHigh);
    }
}
