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

    private sealed class NestedRunner : IGitRunner
    {
        private static readonly string RepoDir = Repo.Replace('\\', '/');
        private static readonly string OtherDir = Other.Replace('\\', '/');

        public bool CommittedB { get; private set; }
        public bool CommittedA { get; private set; }
        public bool PushedB { get; private set; }
        public bool PushedA { get; private set; }
        public List<(string Dir, string Line)> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var dir = workingDirectory.Replace('\\', '/');
            Calls.Add((dir, string.Join(' ', arguments)));
            return Task.FromResult(Answer(dir, arguments));
        }

        private GitResult Answer(string dir, IReadOnlyList<string> args)
        {
            var inB = dir.EndsWith("external/A/B", StringComparison.Ordinal);
            var inA = !inB && dir.EndsWith("external/A", StringComparison.Ordinal);
            var dirtyB = !CommittedB;
            var dirtyA = CommittedB && !CommittedA;
            var unpushedB = !PushedB;
            var unpushedA = CommittedA && !PushedA;
            var plus = CommittedA ? "+" : " ";

            switch (args[0])
            {
                case "worktree":
                    return new GitResult(true, 0, $"worktree {RepoDir}\nworktree {OtherDir}\n");
                case "submodule":
                    return new GitResult(true, 0, args.Contains("--recursive")
                        ? $"{plus}abc external/A (heads/main)\n abc external/A/B (heads/main)\n"
                        : $"{plus}abc external/A (heads/main)\n");
                case "rev-parse":
                    return new GitResult(true, 0, args.Contains("--abbrev-ref") ? "feat/x\n" : "abc\n");
                case "status":
                    return new GitResult(true, 0, (inB && dirtyB) || (inA && dirtyA) ? " M file\n" : string.Empty);
                case "log":
                    return new GitResult(true, 0, (inB && unpushedB) || (inA && unpushedA) ? "def work\n" : string.Empty);
                case "commit":
                    CommittedB |= inB;
                    CommittedA |= inA;
                    return new GitResult(true, 0, string.Empty);
                case "push":
                    PushedB |= inB;
                    PushedA |= inA;
                    return new GitResult(true, 0, string.Empty);
                default:
                    return new GitResult(true, 0, string.Empty);
            }
        }
    }

    [Fact]
    public async Task ANestedSubmoduleWithWork_CommitsEachParentPointerUpTheTree_ThenRemoves()
    {
        var runner = new NestedRunner();
        var service = new SourceControlService(runner);

        var sequence = await service.PlanWorktreeRemoveAsync(Repo, Other, "save nested work");
        var result = await service.ConfirmAsync(sequence.Token);

        Assert.True(result.Ok, result.Output);
        var calls = runner.Calls;
        int Find(string dirEnd, string line) => calls.FindIndex(c => c.Dir.EndsWith(dirEnd, StringComparison.Ordinal) && c.Line.StartsWith(line, StringComparison.Ordinal));
        var bCommit = Find("external/A/B", "commit -m save nested work");
        var bPush = Find("external/A/B", "push origin feat/x");
        var aAdd = Find("external/A", "add -- .");
        var aCommit = Find("external/A", "commit -m save nested work");
        var aPush = Find("external/A", "push origin feat/x");
        var pointer = calls.FindIndex(c => c.Line.StartsWith("commit -m Update external/A pointer", StringComparison.Ordinal));
        var remove = calls.FindIndex(c => c.Line.StartsWith("worktree remove", StringComparison.Ordinal));
        Assert.True(bCommit >= 0 && bPush > bCommit && aAdd > bPush && aCommit > aAdd && aPush > aCommit && pointer > aPush && remove > pointer,
            string.Join(" | ", calls.Select(c => c.Dir + " :: " + c.Line)));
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

    [Fact]
    public async Task TheIdeHoldingTheWorktreeIsClosedBeforeTheRemove()
    {
        var runner = new Runner(dirty: false);
        var removedBeforeClose = true;
        var ide = new FakeIdeCloser { OnClose = () => removedBeforeClose = runner.Calls.Any(c => c.Line.StartsWith("worktree remove", StringComparison.Ordinal)) };
        var service = new SourceControlService(runner, ide: ide);
        var sequence = await service.PlanWorktreeRemoveAsync(Repo, Other, null);

        var result = await service.ConfirmAsync(sequence.Token);

        Assert.True(result.Ok);
        Assert.Equal([Path.GetFullPath(Path.Combine(Repo, Other))], ide.Folders);
        Assert.False(removedBeforeClose);
        Assert.Contains(runner.Calls, c => c.Line.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnIdeThatWillNotCloseStopsTheRemove()
    {
        var runner = new Runner(dirty: false);
        var ide = new FakeIdeCloser { Error = "Unsaved documents" };
        var service = new SourceControlService(runner, ide: ide);
        var sequence = await service.PlanWorktreeRemoveAsync(Repo, Other, null);

        var result = await service.ConfirmAsync(sequence.Token);

        Assert.False(result.Ok);
        Assert.Contains("Unsaved documents", result.Output);
        Assert.DoesNotContain(runner.Calls, c => c.Line.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    private sealed class FakeIdeCloser : IIdeCloser
    {
        public string? Error { get; init; }

        public Action? OnClose { get; init; }

        public List<string> Folders { get; } = [];

        public Task<IdeClosed> CloseAsync(string folder, CancellationToken ct)
        {
            Folders.Add(folder);
            OnClose?.Invoke();
            return Task.FromResult(new IdeClosed(Error, _ => Task.FromResult<string?>(null)));
        }
    }
}
