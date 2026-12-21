using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A worktree_add with a start ref inits the submodules inside the new worktree, not inside the ref's name.</summary>
public sealed class WorktreeAddSubmoduleInitTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "wasi-" + Guid.NewGuid().ToString("N"));

    public WorktreeAddSubmoduleInitTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    private sealed class WorktreeRunner(string path) : IGitRunner
    {
        public List<(string Cwd, string[] Args)> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add((workingDirectory, arguments.ToArray()));
            // Like git.exe: a folder that does not exist cannot be launched.
            if (!Directory.Exists(workingDirectory))
            {
                throw new InvalidOperationException("Could not start git.");
            }

            if (arguments[0] == "worktree" && arguments[1] == "add")
            {
                Directory.CreateDirectory(path);
            }

            return Task.FromResult(new GitResult(true, 0, string.Empty));
        }
    }

    private sealed class Rules(string repo) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) => (repo, new EffectiveRules(RepoRules.Empty, null));
    }

    [Fact]
    public async Task WorktreeAddWithStartRef_InitsSubmodulesInsideTheNewWorktree()
    {
        var path = Path.Combine(_repo, "wt-from");
        var runner = new WorktreeRunner(path);
        var service = new SourceControlService(runner, new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "worktree_add", branch: "feat/x", path: path, from: "wip");
        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        var init = runner.Calls.Single(c => c.Args.SequenceEqual(["submodule", "update", "--init", "--recursive"]));
        Assert.Equal(Path.GetFullPath(path), init.Cwd);
    }

    [Fact]
    public async Task WorktreeAddWithBranch_CreatesTheBranchInEachSubmoduleAtItsPin()
    {
        var path = Path.Combine(_repo, "wt-branch");
        var runner = new SubmoduleRunner(path);
        var service = new SourceControlService(runner, new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "worktree_add", branch: "feat/x", path: path, from: "wip");
        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        var sub = Path.Combine(Path.GetFullPath(path), "external", "ProcessHelpers");
        Assert.Contains(runner.Calls, c => c.Cwd == sub && c.Args.SequenceEqual(["switch", "-c", "feat/x"]));
    }

    private sealed class SubmoduleRunner(string path) : IGitRunner
    {
        public List<(string Cwd, string[] Args)> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add((workingDirectory, arguments.ToArray()));
            if (!Directory.Exists(workingDirectory))
            {
                throw new InvalidOperationException("Could not start git.");
            }

            if (arguments[0] == "worktree" && arguments[1] == "add")
            {
                Directory.CreateDirectory(Path.Combine(path, "external", "ProcessHelpers"));
            }

            if (arguments.SequenceEqual(["submodule", "status", "--recursive"]))
            {
                return Task.FromResult(new GitResult(true, 0, " 94c8b310f28bbcd3f3643c0a81d3a9649ccf3254 external/ProcessHelpers (heads/wip)\n"));
            }

            // No existing branch of that name in the submodule.
            if (arguments.SequenceEqual(["show-ref", "--verify", "--quiet", "refs/heads/feat/x"]))
            {
                return Task.FromResult(new GitResult(false, 1, string.Empty));
            }

            return Task.FromResult(new GitResult(true, 0, string.Empty));
        }
    }
}
