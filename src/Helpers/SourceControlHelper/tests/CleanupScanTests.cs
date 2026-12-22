using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>The read-only cleanup scan: worktree state, merge state, and submodule depth order.</summary>
public sealed class CleanupScanTests
{
    private sealed class FakeGit(Dictionary<string, GitResult> answers) : IGitRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var key = workingDirectory + "|" + string.Join(' ', arguments);
            Calls.Add(key);
            return Task.FromResult(answers.TryGetValue(key, out var result) ? result : new GitResult(true, 0, string.Empty));
        }
    }

    private const string Repo = "C:/repo";
    private const string Wt = "C:/repo-wt/feature";

    private static string Porcelain(params string[] blocks) => string.Join("\n", blocks) + "\n";

    [Fact]
    public async Task CleanMergedWorktreeIsReportedClean()
    {
        var git = new FakeGit(new()
        {
            [Repo + "|worktree list --porcelain"] = new(true, 0, Porcelain($"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature")),
            [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.Empty),
            [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
            [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
        });

        var scan = await CleanupScanner.ScanAsync(git, Repo);

        var entry = Assert.Single(scan.Worktrees);
        Assert.False(entry.Dirty);
        Assert.True(entry.MergedIntoWip);
        Assert.Equal("feature", entry.Branch);
    }

    [Fact]
    public async Task UntrackedOrModifiedTopLevelFileMakesTheWorktreeDirty()
    {
        var git = new FakeGit(new()
        {
            [Repo + "|worktree list --porcelain"] = new(true, 0, Porcelain($"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature")),
            [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, "?? notes.txt\n"),
            [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
            [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
        });

        var scan = await CleanupScanner.ScanAsync(git, Repo);

        Assert.True(Assert.Single(scan.Worktrees).Dirty);
    }

    [Fact]
    public async Task LockedWorktreeIsReported()
    {
        var git = new FakeGit(new()
        {
            [Repo + "|worktree list --porcelain"] = new(true, 0, Porcelain($"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\nlocked in use")),
            [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.Empty),
            [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
            [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
        });

        var scan = await CleanupScanner.ScanAsync(git, Repo);

        Assert.True(Assert.Single(scan.Worktrees).Locked);
    }

    [Fact]
    public async Task DetachedHeadWorktreeHasNoBranch()
    {
        var git = new FakeGit(new()
        {
            [Repo + "|worktree list --porcelain"] = new(true, 0, Porcelain($"worktree {Wt}\nHEAD abc\ndetached")),
            [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.Empty),
            [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
        });

        var scan = await CleanupScanner.ScanAsync(git, Repo);

        var entry = Assert.Single(scan.Worktrees);
        Assert.True(entry.Detached);
        Assert.Null(entry.Branch);
        Assert.False(entry.MergedIntoWip);
    }

    [Fact]
    public async Task SubmodulesAreListedDeepestFirst()
    {
        var git = new FakeGit(new()
        {
            [Repo + "|worktree list --porcelain"] = new(true, 0, Porcelain($"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature")),
            [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.Empty),
            [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
            [Wt + "|submodule status --recursive"] = new(true, 0, " 1111 external/A (heads/wip)\n 2222 external/A/inner (heads/wip)\n"),
            [Wt + "|status --porcelain"] = new(true, 0, string.Empty),
        });

        var scan = await CleanupScanner.ScanAsync(git, Repo);

        var order = scan.Worktrees.Single().Submodules.Select(s => s.Path).ToList();
        Assert.Equal(["external/A/inner", "external/A"], order);
    }
}
