using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A new branch's plan text names the branch it is cut from, so the person sees the base before approving.</summary>
public sealed class CreateBranchBaseTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "cbb-" + Guid.NewGuid().ToString("N"));

    public CreateBranchBaseTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    private sealed class HeadRunner(string head) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments.Contains("--abbrev-ref")
                ? new GitResult(true, 0, head + "\n")
                : new GitResult(true, 0, string.Empty));
    }

    private sealed class Rules(string repo) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) => (repo, new EffectiveRules(RepoRules.Empty, null));
    }

    [Fact]
    public async Task CreateBranch_PlanTextNamesTheBranchItIsCutFrom()
    {
        var service = new SourceControlService(new HeadRunner("wip"), new Rules(_repo));

        var plan = await service.PlanAsync(_repo, "create_branch", branch: "feat/y");

        Assert.Contains("from HEAD (wip)", plan.Description);
    }
}
