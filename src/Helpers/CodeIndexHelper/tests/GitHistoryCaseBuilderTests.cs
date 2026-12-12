using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class GitHistoryCaseBuilderTests : IDisposable
{
    private readonly TempGitRepo _git = new();

    private string _repo => _git.RepoPath;

    public void Dispose() => _git.Dispose();

    [Fact]
    public void BuildsNewestFirstAndKeepsOnlyFilesThatStillExist()
    {
        Commit("add a and b", ("a.txt", "1"), ("b.txt", "1"));
        Commit("change a", ("a.txt", "2"));
        Commit("remove b", ("b.txt", null));

        var cases = GitHistoryCaseBuilder.Build(_repo, 10);

        Assert.Equal(2, cases.Count);
        Assert.Equal("change a", cases[0].Query);
        Assert.Equal(new[] { "a.txt" }, cases[0].ExpectedPaths);
        Assert.Equal("add a and b", cases[1].Query);
        Assert.Equal(new[] { "a.txt" }, cases[1].ExpectedPaths);
        Assert.Equal(40, cases[0].Id.Length);
    }

    [Fact]
    public void RespectsMaxCases()
    {
        Commit("one", ("a.txt", "1"));
        Commit("two", ("a.txt", "2"));

        Assert.Single(GitHistoryCaseBuilder.Build(_repo, 1));
    }

    [Fact]
    public void SkipsCommitsThatTouchTooManyFiles()
    {
        Commit("big", ("a.txt", "1"), ("b.txt", "1"), ("c.txt", "1"));

        Assert.Empty(GitHistoryCaseBuilder.Build(_repo, 10, maxFilesPerCommit: 2));
    }

    private void Commit(string message, params (string Name, string? Content)[] files) => _git.Commit(message, files);
}
