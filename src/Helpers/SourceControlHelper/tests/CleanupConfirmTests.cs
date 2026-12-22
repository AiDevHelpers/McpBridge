using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>Confirm of a publish cleanup token: the chain runs in order against a git that changes state as commands run, and a rejected push stops it before any removal.</summary>
public sealed class CleanupConfirmTests
{
    private const string Repo = "C:/repo";
    private const string Wt = "C:/repo-wt/feature";
    private static readonly string Sub = Path.Combine(Wt, "external/A");

    /// <summary>A git double whose answers follow the state the commands leave behind: a commit cleans the submodule, a merge makes the branch an ancestor of wip.</summary>
    private sealed class StatefulGit(bool pushFails) : IGitRunner
    {
        public List<string> Calls { get; } = [];
        private bool _subDirty = true;
        private bool _featureMerged;

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var key = workingDirectory + "|" + string.Join(' ', arguments);
            Calls.Add(key);
            return Task.FromResult(Answer(workingDirectory, arguments));
        }

        private GitResult Answer(string dir, IReadOnlyList<string> args)
        {
            var line = string.Join(' ', args);
            if (dir == Repo && line == "worktree list --porcelain")
            {
                return Ok($"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\n\n");
            }

            if (dir == Repo && line == "merge-base --is-ancestor feature wip")
            {
                return _featureMerged ? Ok(string.Empty) : new GitResult(false, 1, string.Empty);
            }

            if (dir == Repo && args[0] == "merge" && args[^1] == "feature")
            {
                _featureMerged = true;
                return Ok(string.Empty);
            }

            if (dir == Wt && line == "submodule status --recursive")
            {
                return Ok(" 1111 external/A (heads/feat/s)\n");
            }

            if (dir == Sub && line == "status --porcelain")
            {
                return Ok(_subDirty ? " M file\n" : string.Empty);
            }

            if (dir == Sub && line == "rev-parse --abbrev-ref HEAD")
            {
                return Ok("feat/s\n");
            }

            if (dir == Sub && args[0] == "commit")
            {
                _subDirty = false;
                return Ok(string.Empty);
            }

            if (dir == Sub && args[0] == "push")
            {
                return pushFails ? new GitResult(false, 1, "rejected") : Ok(string.Empty);
            }

            return Ok(string.Empty);
        }

        private static GitResult Ok(string output) => new(true, 0, output);
    }

    [Fact]
    public async Task ConfirmRunsPublishMergeRemoveDeleteInOrder()
    {
        var git = new StatefulGit(pushFails: false);
        var service = new SourceControlService(git);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.True(result.Ok, result.Output);
        var expected = new[]
        {
            Sub + "|commit -m Publish external/A for branch cleanup",
            Sub + "|push origin wip",
            Wt + "|add -- external/A",
            Repo + "|merge --no-ff --no-edit feature",
            Repo + "|worktree remove " + Wt,
            Repo + "|branch -D feature",
        };
        var positions = expected.Select(e => git.Calls.FindIndex(c => c.StartsWith(e, StringComparison.Ordinal))).ToArray();
        Assert.True(positions.All(p => p >= 0), string.Join("\n", git.Calls));
        Assert.Equal(positions.OrderBy(p => p), positions);
    }

    [Fact]
    public async Task RejectedPushStopsBeforeAnyRemoval()
    {
        var git = new StatefulGit(pushFails: true);
        var service = new SourceControlService(git);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.False(result.Ok);
        Assert.DoesNotContain(git.Calls, c => c.StartsWith(Wt + "|add -- external/A", StringComparison.Ordinal));
        Assert.DoesNotContain(git.Calls, c => c.Contains("worktree remove", StringComparison.Ordinal));
        Assert.DoesNotContain(git.Calls, c => c.Contains("branch -D", StringComparison.Ordinal));
    }
}
