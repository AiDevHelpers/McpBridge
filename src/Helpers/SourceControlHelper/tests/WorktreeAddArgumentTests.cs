using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A worktree_add with a folder but no branch and no start ref is refused and names from, as the self test requires.</summary>
public sealed class WorktreeAddArgumentTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "wtarg-" + Guid.NewGuid().ToString("N"));

    public WorktreeAddArgumentTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    private sealed class Ok : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(new GitResult(true, 0, string.Empty));
    }

    private sealed class Rules(string repo) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) => (repo, new EffectiveRules(RepoRules.Empty, null));
    }

    [Fact]
    public async Task AFolderWithNoBranchAndNoFromNamesFrom()
    {
        var service = new SourceControlService(new Ok(), new Rules(_repo));
        var folder = Path.Combine(_repo, "wt");

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_repo, "worktree_add", path: folder));

        Assert.Contains("from", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
