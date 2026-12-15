using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A worktree with no branch is a detached checkout of a start ref, so it needs a folder and that ref.</summary>
public sealed class DetachedWorktreeAddTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "dwa-" + Guid.NewGuid().ToString("N"));

    public DetachedWorktreeAddTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    private sealed class NoopRunner : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(new GitResult(true, 0, string.Empty));
    }

    private sealed class Rules(string repo) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) => (repo, new EffectiveRules(RepoRules.Empty, null));
    }

    [Fact]
    public async Task DetachedWorktreeAdd_PlansDetachAtTheStartRef()
    {
        var service = new SourceControlService(new NoopRunner(), new Rules(_repo));
        var path = Path.Combine(_repo, "wt-detached");

        var plan = await service.PlanAsync(_repo, "worktree_add", path: path, from: "origin/wip");

        Assert.Contains("worktree add --detach", plan.Description);
        Assert.Contains("origin/wip", plan.Description);
        Assert.DoesNotContain(" -b ", plan.Description);
    }
}
