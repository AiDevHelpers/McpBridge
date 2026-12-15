using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>git.exe is found on PATH, then in the standard Git for Windows folders; null when it is nowhere.</summary>
public sealed class GitExecutableTests
{
    private static readonly string[] Standard = [@"C:\Program Files\Git\cmd", @"C:\Program Files\Git\bin"];

    [Fact]
    public void FindsGitOnPathFirst()
    {
        var found = ExecutableLocator.Find("git.exe", @"C:\tools;C:\git\bin", p => p == @"C:\git\bin\git.exe" || p == @"C:\Program Files\Git\cmd\git.exe", Standard, []);

        Assert.Equal(@"C:\git\bin\git.exe", found);
    }

    [Fact]
    public void FallsBackToTheStandardInstallWhenPathHasNoGit()
    {
        var found = ExecutableLocator.Find("git.exe", @"C:\tools", p => p == @"C:\Program Files\Git\cmd\git.exe", Standard, []);

        Assert.Equal(@"C:\Program Files\Git\cmd\git.exe", found);
    }

    [Fact]
    public void FallsBackToTheBinFolderInstall()
    {
        var found = ExecutableLocator.Find("git.exe", null, p => p == @"C:\Program Files\Git\bin\git.exe", Standard, []);

        Assert.Equal(@"C:\Program Files\Git\bin\git.exe", found);
    }

    [Fact]
    public void ReturnsNullWhenGitIsNowhere()
    {
        var found = ExecutableLocator.Find("git.exe", @"C:\tools", _ => false, Standard, []);

        Assert.Null(found);
    }
}

public sealed class ExecutableSearchTests
{
    [Fact]
    public void SearchesTheRootsWhenPathAndFallbacksMiss()
    {
        var found = ExecutableLocator.Find("tool.exe", @"C:\tools", _ => false, [], [@"D:\apps"],
            (root, name) => root == @"D:\apps" && name == "tool.exe" ? [@"D:\apps\suite\bin\tool.exe"] : []);

        Assert.Equal(@"D:\apps\suite\bin\tool.exe", found);
    }

    [Fact]
    public void AFailingRootIsSkippedNotFatal()
    {
        var found = ExecutableLocator.Find("tool.exe", null, _ => false, [], [@"D:\locked", @"D:\apps"],
            (root, name) => root == @"D:\locked" ? throw new UnauthorizedAccessException() : [@"D:\apps\tool.exe"]);

        Assert.Equal(@"D:\apps\tool.exe", found);
    }
}
