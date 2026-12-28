using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateSubmodulesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-submodule-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Folder(string relative) => Directory.CreateDirectory(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private void Gitmodules(string relative, params (string Path, string Url)[] entries)
    {
        Folder(relative);
        var text = string.Concat(entries.Select(e => $"[submodule \"{e.Path}\"]\n\tpath = {e.Path}\n\turl = {e.Url}\n"));
        File.WriteAllText(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar), ".gitmodules"), text);
    }

    [Fact]
    public void NoGitmodulesGivesNoSubmodules()
    {
        Folder("");
        Assert.Empty(GateSubmodules.Discover(_root));
    }

    [Fact]
    public void ListsSubmodulesInFileOrder()
    {
        Gitmodules("", ("external/A", "https://example.test/a.git"), ("external/B", "https://example.test/b.git"));
        Folder("external/A");
        Folder("external/B");

        Assert.Equal(["external/A", "external/B"], GateSubmodules.Discover(_root));
    }

    [Fact]
    public void NestedSubmodulesAreFoundAfterTheirParent()
    {
        Gitmodules("", ("libs/outer", "https://example.test/outer.git"));
        Gitmodules("libs/outer", ("inner", "https://example.test/inner.git"));
        Folder("libs/outer/inner");

        Assert.Equal(["libs/outer", "libs/outer/inner"], GateSubmodules.Discover(_root));
    }

    [Fact]
    public void SameUrlIsCountedOnce()
    {
        Gitmodules("", ("one", "https://example.test/same.git"), ("two", "https://example.test/SAME.git/"));
        Folder("one");
        Folder("two");

        Assert.Equal(["one"], GateSubmodules.Discover(_root));
    }

    [Fact]
    public void FolderNotCheckedOutIsSkipped()
    {
        Gitmodules("", ("missing", "https://example.test/missing.git"));

        Assert.Empty(GateSubmodules.Discover(_root));
    }

    [Fact]
    public void SubmoduleStepsRunInTheirOwnFolder()
    {
        Gitmodules("", ("external/Plugins", "https://example.test/plugins.git"));
        Folder("external/Plugins");
        File.WriteAllText(Path.Combine(_root, "Root.sln"), string.Empty);
        File.WriteAllText(Path.Combine(_root, "external", "Plugins", "Plugins.sln"), string.Empty);

        var steps = GatePlanner.Plan(_root);

        var build = Assert.Single(steps, s => s.Name == "external/Plugins: dotnet build");
        Assert.Equal(Path.Combine(_root, "external", "Plugins"), build.WorkingDirectory);
        Assert.Contains("Plugins.sln", build.Arguments);
    }
}
