using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A new branch made from a remote-tracking ref does not track it, so a push cannot land on origin/wip by accident.</summary>
public sealed class WorktreeNoTrackTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "nt-" + Guid.NewGuid().ToString("N"));

    public WorktreeNoTrackTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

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
    public async Task WorktreeAddFromARemoteRef_PlansNoTrack()
    {
        var service = new SourceControlService(new NoopRunner(), new Rules(_repo));
        var path = Path.Combine(_repo, "wt-feature");

        var plan = await service.PlanAsync(_repo, "worktree_add", branch: "feat/x", path: path, from: "origin/wip");

        Assert.Contains("--no-track", plan.Description);
    }
}
