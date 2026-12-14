using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>Removing a worktree whose submodule has work: one token stages, commits and pushes it, then removes the worktree.</summary>
public sealed class WorktreeRemoveSequenceTests
{
    private static readonly string Repo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wrs-repo"));
    private static readonly string Other = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wrs-other"));

    private sealed class Runner(bool dirty = true, string subBranch = "feat/x") : IGitRunner
    {
        public bool Committed { get; private set; }
        public bool Pushed { get; private set; }
        public bool FailPush { get; set; }
        public List<(string Dir, string Line)> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var line = string.Join(' ', arguments);
            Calls.Add((workingDirectory, line));
            var inSub = workingDirectory.Replace('\\', '/').EndsWith("external/AgentHelpers", StringComparison.Ordinal);
            GitResult result = arguments[0] switch
            {
                "worktree" when arguments[1] == "list" => new GitResult(true, 0, $"worktree {Repo.Replace('\\', '/')}\nworktree {Other.Replace('\\', '/')}\n"),
                "submodule" when arguments[1] == "status" => new GitResult(true, 0, (Committed ? "+def" : " abc") + " external/AgentHelpers (heads/feat/x)\n"),
                "status" when inSub => new GitResult(true, 0, dirty && !Committed ? " M file.cs\n" : string.Empty),
                "log" when inSub => new GitResult(true, 0, Committed && !Pushed ? "def update\n" : string.Empty),
                "rev-parse" when inSub && arguments.Contains("--abbrev-ref") => new GitResult(true, 0, subBranch + "\n"),
                "rev-parse" when inSub => new GitResult(true, 0, (Committed ? "def" : "abc") + "\n"),
                "commit" when inSub => Commit(),
                "push" when inSub => Push(),
                _ => new GitResult(true, 0, string.Empty),
            };
            return Task.FromResult(result);
        }

        private GitResult Commit()
        {
            Committed = true;
            return new GitResult(true, 0, string.Empty);
        }

        private GitResult Push()
        {
            if (FailPush)
            {
                return new GitResult(false, 1, "rejected");
            }

            Pushed = true;
            return new GitResult(true, 0, string.Empty);
        }
    }

    [Fact]
    public async Task ADirtySubmodule_IsStagedCommittedPushedThenTheWorktreeIsRemoved_UnderOneToken()
    {
        var runner = new Runner();
        var service = new SourceControlService(runner);

        var sequence = await service.PlanWorktreeRemoveAsync(Repo, Other, "save submodule work");
        var result = await service.ConfirmAsync(sequence.Token);

        Assert.True(result.Ok, result.Output);
        var lines = runner.Calls.Select(c => c.Line).ToList();
        var stage = lines.IndexOf("add -- .");
        var commit = lines.FindIndex(l => l.StartsWith("commit -m save submodule work", StringComparison.Ordinal));
        var push = lines.IndexOf("push origin feat/x");
        var pointer = lines.FindIndex(l => l.StartsWith("commit -m Update external/AgentHelpers pointer", StringComparison.Ordinal));
        var deinit = lines.IndexOf("submodule deinit -f --all");
        var remove = lines.FindIndex(l => l.StartsWith("worktree remove", StringComparison.Ordinal));
        Assert.True(stage >= 0 && commit > stage && push > commit && pointer > push && deinit > pointer && remove > deinit, string.Join(" | ", lines));
    }

    [Fact]
    public async Task ADirtySubmoduleWithNoMessage_IsRefusedAtPlan()
    {
        var service = new SourceControlService(new Runner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanWorktreeRemoveAsync(Repo, Other, null));
    }

    [Fact]
    public async Task ACleanWorktree_PlansOnlyTheRemove()
    {
        var service = new SourceControlService(new Runner(dirty: false));

        var sequence = await service.PlanWorktreeRemoveAsync(Repo, Other, null);

        Assert.Single(sequence.Steps);
        Assert.Equal("worktree_remove", sequence.Steps[0].Action);
    }

    [Fact]
    public async Task ASubmoduleOnADetachedHead_IsRefusedAtPlan()
    {
        var service = new SourceControlService(new Runner(subBranch: "HEAD"));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanWorktreeRemoveAsync(Repo, Other, "save"));
    }

    [Fact]
    public async Task AFailedPush_StopsBeforeTheWorktreeIsTouched()
    {
        var runner = new Runner { FailPush = true };
        var service = new SourceControlService(runner);
        var sequence = await service.PlanWorktreeRemoveAsync(Repo, Other, "save");

        var result = await service.ConfirmAsync(sequence.Token);

        Assert.False(result.Ok);
        Assert.DoesNotContain(runner.Calls, c => c.Line == "submodule deinit -f --all" || c.Line.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRemoveIsNotHighWhenNothingElseIs()
    {
        var service = new SourceControlService(new Runner());

        var sequence = await service.PlanWorktreeRemoveAsync(Repo, Other, "save");

        Assert.False(service.IsDestructive(sequence.Token));
    }
}
