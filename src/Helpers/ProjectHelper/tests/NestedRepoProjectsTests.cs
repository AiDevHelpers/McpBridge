using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class NestedRepoProjectsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nested-" + Guid.NewGuid().ToString("N"));

    public NestedRepoProjectsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "App"));
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        File.WriteAllText(Path.Combine(_root, "src", "App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        // A submodule checkout has a .git file, not a folder.
        var sub = Path.Combine(_root, "external", "Lib");
        Directory.CreateDirectory(Path.Combine(sub, "src"));
        File.WriteAllText(Path.Combine(sub, ".git"), "gitdir: ../../.git/modules/Lib");
        File.WriteAllText(Path.Combine(sub, "src", "Lib.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void NestedRepositoryProjectsAreAuditedByTheirOwnRepo()
    {
        var paths = ProjectFiles.Read(_root).Select(p => p.Path).ToList();

        Assert.Contains("src/App/App.csproj", paths);
        Assert.DoesNotContain(paths, p => p.Contains("Lib.csproj"));
    }
}
