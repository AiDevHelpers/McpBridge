using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class IndexLocatorTests
{
    [Fact]
    public void DefaultDirectoryIsUnderProgramData()
    {
        var path = IndexLocator.DatabasePath(@"C:\src\vf\VideoForensics.sln", null);

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        Assert.StartsWith(Path.Combine(programData, "AiDevHelpers", "index"), path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".db", path);
    }

    [Fact]
    public void ConfiguredDirectoryOverridesTheDefault()
    {
        var path = IndexLocator.DatabasePath(@"C:\src\vf\VideoForensics.sln", @"D:\idx");

        Assert.StartsWith(@"D:\idx", path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EverySolutionHasItsOwnFile()
    {
        var a = IndexLocator.DatabasePath(@"C:\src\vf\A.sln", @"D:\idx");
        var b = IndexLocator.DatabasePath(@"C:\src\vf\B.slnx", @"D:\idx");
        var sameName = IndexLocator.DatabasePath(@"C:\src\other\A.sln", @"D:\idx");

        Assert.NotEqual(a, b);
        Assert.NotEqual(a, sameName);
        Assert.Equal(a, IndexLocator.DatabasePath(@"C:\src\vf\A.sln", @"D:\idx"));
    }

    [Fact]
    public void ASubmoduleSolutionInALinkedWorktreeMapsToTheMainCheckout()
    {
        using var library = new TempGitRepo();
        library.Commit("init", ("Lib.sln", "x"));
        using var app = new TempGitRepo();
        app.Commit("init", ("App.sln", "x"));
        app.Run("-c", "protocol.file.allow=always", "submodule", "add", "-q", library.RepoPath, "external/Lib");
        app.Run("commit", "-q", "-m", "submodule");
        var worktree = app.RepoPath + "-wt";
        app.Run("worktree", "add", "-q", worktree);
        try
        {
            app.Run("-C", worktree, "-c", "protocol.file.allow=always", "submodule", "update", "--init", "-q");

            var main = Path.Combine(app.RepoPath, "external", "Lib", "Lib.sln");
            var linked = Path.Combine(worktree, "external", "Lib", "Lib.sln");

            Assert.Equal(main, IndexLocator.MainEquivalent(linked), ignoreCase: true);
            Assert.Equal(main, IndexLocator.MainEquivalent(main), ignoreCase: true);
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(worktree, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);

            Directory.Delete(worktree, true);
        }
    }
}
