using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class RecentReposTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "recent-repos-tests", Guid.NewGuid().ToString("N"));

    public RecentReposTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string File => Path.Combine(_root, "recent-repos.json");

    [Fact]
    public void A_missing_file_has_no_repos()
    {
        Assert.Empty(new RecentRepos(File).All());
    }

    [Fact]
    public void The_most_recent_repo_comes_first_and_each_repo_appears_once()
    {
        var recent = new RecentRepos(File);
        recent.Add(@"F:\source\a");
        recent.Add(@"F:\source\b");
        recent.Add(@"F:\source\a");

        Assert.Equal(new[] { @"F:\source\a", @"F:\source\b" }, recent.All());
    }

    [Fact]
    public void The_list_survives_a_restart()
    {
        new RecentRepos(File).Add(@"F:\source\a");

        Assert.Equal(new[] { @"F:\source\a" }, new RecentRepos(File).All());
    }

    [Fact]
    public void The_list_keeps_at_most_fifty_repos()
    {
        var recent = new RecentRepos(File);
        for (var i = 0; i < 60; i++)
        {
            recent.Add($@"F:\source\repo{i}");
        }

        Assert.Equal(50, recent.All().Count);
        Assert.Equal(@"F:\source\repo59", recent.All()[0]);
    }
}
