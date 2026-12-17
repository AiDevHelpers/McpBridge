using System.Text.Json;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class PolicyWriterTests : IDisposable
{
    private const string TrayExe = @"C:\Program Files\AiDevHelpers\AiDevHelpers.Tray.exe";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "policy-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string PolicyPath => Path.Combine(_folder, "policy.json");

    private static PolicyCaller Tray(uint session = 2, uint console = 2) => new(TrayExe, TrayExe, session, console);

    private static PolicyCaller Other(string image = @"C:\Users\someone\AppData\Local\Temp\client.exe") => new(image, TrayExe, 2, 2);

    private void SeedPolicy(string json)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PolicyPath, json);
    }

    [Fact]
    public void InstalledTrayInTheConsoleSessionWritesTheChanges()
    {
        var result = PolicyWriter.Write(_folder, "files=deny;git=request", Tray());

        Assert.True(result.Ok);
        Assert.True(File.Exists(PolicyPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(PolicyPath));
        var categories = doc.RootElement.GetProperty("categories");
        Assert.Equal("deny", categories.GetProperty("files").GetString());
        Assert.Equal("request", categories.GetProperty("git").GetString());
        Assert.Equal("deny", result.Stored!["files"]);
        Assert.Equal("request", result.Stored["git"]);
    }

    [Fact]
    public void AllowRemovesTheCategoryFromTheFile()
    {
        SeedPolicy("""{"categories":{"git":"deny","files":"request"}}""");

        var result = PolicyWriter.Write(_folder, "git=allow", Tray());

        Assert.True(result.Ok);
        using var doc = JsonDocument.Parse(File.ReadAllText(PolicyPath));
        var categories = doc.RootElement.GetProperty("categories");
        Assert.False(categories.TryGetProperty("git", out _));
        Assert.Equal("request", categories.GetProperty("files").GetString());
    }

    [Fact]
    public void ImagePathIsComparedWithoutRegardToCase()
    {
        var result = PolicyWriter.Write(_folder, "files=deny", new PolicyCaller(TrayExe.ToUpperInvariant(), TrayExe, 2, 2));

        Assert.True(result.Ok);
    }

    [Fact]
    public void AnotherProgramRunningAsTheSameUserIsRefusedAndTheFileIsUnchanged()
    {
        const string before = """{"categories":{"git":"deny"}}""";
        SeedPolicy(before);

        var result = PolicyWriter.Write(_folder, "files=deny", Other());

        Assert.False(result.Ok);
        Assert.Null(result.Stored);
        Assert.Equal(before, File.ReadAllText(PolicyPath));
    }

    [Fact]
    public void TheTrayOutsideTheConsoleSessionIsRefused()
    {
        SeedPolicy("""{"categories":{"git":"deny"}}""");

        var result = PolicyWriter.Write(_folder, "files=deny", Tray(session: 3, console: 2));

        Assert.False(result.Ok);
        Assert.Equal("""{"categories":{"git":"deny"}}""", File.ReadAllText(PolicyPath));
    }

    [Fact]
    public void AnUnknownCategoryRefusesTheWholeChange()
    {
        SeedPolicy("""{"categories":{"git":"deny"}}""");

        var result = PolicyWriter.Write(_folder, "files=deny;bogus=deny", Tray());

        Assert.False(result.Ok);
        Assert.Equal("""{"categories":{"git":"deny"}}""", File.ReadAllText(PolicyPath));
    }

    [Fact]
    public void AnUnknownModeRefusesTheWholeChange()
    {
        SeedPolicy("""{"categories":{"git":"deny"}}""");

        var result = PolicyWriter.Write(_folder, "files=block", Tray());

        Assert.False(result.Ok);
        Assert.Equal("""{"categories":{"git":"deny"}}""", File.ReadAllText(PolicyPath));
    }

    [Fact]
    public void NoChangesIsRefused()
    {
        var result = PolicyWriter.Write(_folder, "", Tray());

        Assert.False(result.Ok);
        Assert.False(File.Exists(PolicyPath));
    }
}
