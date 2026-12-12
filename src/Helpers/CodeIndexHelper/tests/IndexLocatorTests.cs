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
    public void SameFolderGivesTheSameFileAndDifferentFoldersDiffer()
    {
        var a = IndexLocator.DatabasePath(@"C:\src\vf\A.sln", @"D:\idx");
        var b = IndexLocator.DatabasePath(@"C:\src\vf\B.slnx", @"D:\idx");
        var c = IndexLocator.DatabasePath(@"C:\src\other\A.sln", @"D:\idx");

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}
