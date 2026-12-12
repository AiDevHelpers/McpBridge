using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class RootScannerTests
{
    [Fact]
    public void FindsSolutionsAtAnyDepthIncludingSubmoduleFolders()
    {
        using var fixture = new FixtureSolution();
        fixture.WriteProject("a/A.csproj");
        fixture.WriteSln("a/A.sln", "A.csproj");
        fixture.WriteProject("b/sub/module/M.csproj");
        fixture.WriteSlnx("b/sub/module/M.slnx", "M.csproj");

        var found = RootScanner.FindSolutions(fixture.Root);

        Assert.Equal(2, found.Count);
        Assert.Contains(found, s => s.EndsWith("A.sln", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(found, s => s.EndsWith("M.slnx", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SkipsBuildOutputPackageAndGitFolders()
    {
        using var fixture = new FixtureSolution();
        foreach (var skipped in new[] { "bin", "obj", "node_modules", ".git", ".vs" })
            fixture.Write($"x/{skipped}/Hidden.sln", "Microsoft Visual Studio Solution File\n");
        fixture.Write("x/Real.sln", "Microsoft Visual Studio Solution File\n");

        var found = RootScanner.FindSolutions(fixture.Root);

        Assert.Equal("Real.sln", Path.GetFileName(Assert.Single(found)));
    }

    [Fact]
    public void MissingRootYieldsNothing() =>
        Assert.Empty(RootScanner.FindSolutions(Path.Combine(Path.GetTempPath(), "no-such-root-" + Guid.NewGuid().ToString("N"))));
}
