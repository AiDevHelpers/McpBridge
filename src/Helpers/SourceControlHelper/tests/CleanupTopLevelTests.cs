using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>TopLevelDirty: a worktree's own files count, a submodule's changes alone do not.</summary>
public sealed class CleanupTopLevelTests
{
    private sealed class Fixed(Dictionary<string, GitResult> answers) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(answers.TryGetValue(workingDirectory + "|" + string.Join(' ', arguments), out var r) ? r : new GitResult(true, 0, string.Empty));
    }

    private const string Repo = "C:/repo";
    private const string Wt = "C:/repo-wt/feature";

    private static Fixed Base(string topLevel, string sub) => new(new()
    {
        [Repo + "|worktree list --porcelain"] = new(true, 0, $"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\n\n"),
        [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
        [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.IsNullOrEmpty(sub) ? topLevel : sub),
        [Wt + "|status --porcelain --ignore-submodules=all"] = new(true, 0, topLevel),
        [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
    });

    [Fact]
    public async Task SubmoduleOnlyChangesAreDirtyButNotTopLevel()
    {
        var git = Base(topLevel: string.Empty, sub: " m external/A");

        var scan = await CleanupScanner.ScanAsync(git, Repo);

        var entry = Assert.Single(scan.Worktrees);
        Assert.True(entry.Dirty);
        Assert.False(entry.TopLevelDirty);
    }

    [Fact]
    public async Task SubmoduleBranchIsReported()
    {
        var answers = new Dictionary<string, GitResult>
        {
            [Repo + "|worktree list --porcelain"] = new(true, 0, "worktree " + Wt + "\nHEAD abc\nbranch refs/heads/feature\n\n"),
            [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
            [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, " m external/A\n"),
            [Wt + "|status --porcelain --ignore-submodules=all"] = new(true, 0, string.Empty),
            [Wt + "|submodule status --recursive"] = new(true, 0, " 1111 external/A (heads/feat/s)\n"),
            [Path.Combine(Wt, "external/A") + "|status --porcelain"] = new(true, 0, string.Empty),
            [Path.Combine(Wt, "external/A") + "|rev-parse --abbrev-ref HEAD"] = new(true, 0, "feat/s\n"),
        };

        var scan = await CleanupScanner.ScanAsync(new Fixed(answers), Repo);

        Assert.Equal("feat/s", Assert.Single(Assert.Single(scan.Worktrees).Submodules).Branch);
    }

    [Fact]
    public async Task UntrackedTopLevelFileIsTopLevelDirty()
    {
        var git = Base(topLevel: "?? notes.txt\n", sub: "?? notes.txt\n");

        var scan = await CleanupScanner.ScanAsync(git, Repo);

        Assert.True(Assert.Single(scan.Worktrees).TopLevelDirty);
    }
}
