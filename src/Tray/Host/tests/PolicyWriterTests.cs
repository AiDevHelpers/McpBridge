using AiDevHelpers.Tray.Contracts;
using System.Text.Json;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class EditionWireTests
{
    [Fact]
    public void ASetEditionLineIsParsed()
    {
        Assert.True(TrayEditionWire.TryParse("setedition Insiders", out var edition));
        Assert.Equal("Insiders", edition);
    }

    [Fact]
    public void AnotherVerbIsNotAnEditionLine()
    {
        Assert.False(TrayEditionWire.TryParse("setpolicy ide-read=allow", out _));
    }

    [Fact]
    public void AnEditionWithSpacesIsRefused()
    {
        Assert.False(TrayEditionWire.TryParse("setedition Insiders extra", out _));
    }
}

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

    private static PolicyCaller Tray(bool active = true) => new(TrayExe, TrayExe, active);

    private static PolicyCaller Other(string image = @"C:\Users\someone\AppData\Local\Temp\client.exe") => new(image, TrayExe, true);

    private void SeedPolicy(string json)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PolicyPath, json);
    }

    [Fact]
    public void InstalledTrayInAnActiveSessionWritesTheChanges()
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
    public void APluginEntryKeepsAnExplicitAllow()
    {
        // No entry means deny for a plugin, so allow must be stored, not removed.
        SeedPolicy("""{"categories":{"acme.demo":"deny","git":"deny"}}""");

        var result = PolicyWriter.Write(_folder, "acme.demo=allow;git=allow", Tray());

        Assert.True(result.Ok, result.Message);
        using var doc = JsonDocument.Parse(File.ReadAllText(PolicyPath));
        var categories = doc.RootElement.GetProperty("categories");
        Assert.Equal("allow", categories.GetProperty("acme.demo").GetString());
        Assert.False(categories.TryGetProperty("git", out _));
    }

    [Theory]
    [InlineData("acme=allow")]
    [InlineData("Acme.Demo=allow")]
    [InlineData("acme..demo=allow")]
    public void AMalformedPluginIdIsRefused(string change)
        => Assert.False(PolicyWriter.Write(_folder, change, Tray()).Ok);

    [Fact]
    public void ImagePathIsComparedWithoutRegardToCase()
    {
        var result = PolicyWriter.Write(_folder, "files=deny", new PolicyCaller(TrayExe.ToUpperInvariant(), TrayExe, true));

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
    public void TheTrayInAnInactiveSessionIsRefused()
    {
        SeedPolicy("""{"categories":{"git":"deny"}}""");

        var result = PolicyWriter.Write(_folder, "files=deny", Tray(active: false));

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

    [Fact]
    public async Task AWriteWaitsForAReaderThatHoldsThePolicyOpen()
    {
        SeedPolicy("""{"categories":{"git":"deny"}}""");

        // A scanner or an unlocked Read holds the file without delete sharing, so the replace is refused until it closes.
        var reader = new FileStream(PolicyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(200);
            await reader.DisposeAsync();
        });

        var result = PolicyWriter.Write(_folder, "files=deny", Tray());
        await release;

        Assert.True(result.Ok, result.Message);
        Assert.Contains("files", File.ReadAllText(PolicyPath));
    }

    [Fact]
    public void ConcurrentWritersNeverLoseEachOthersChanges()
    {
        var categories = new[]
        {
            "ide-read", "ide-edit", "ide-debug", "code-index", "semantic-index", "planning", "token-economy", "code-work", "files", "git",
            "build-test", "process-exec", "containers-wsl", "install-setup", "config", "models", "diagnostics", "localization-lint", "timers", "other",
        };

        var results = new PolicyWriteResult[categories.Length];
        Parallel.For(0, categories.Length, new ParallelOptions { MaxDegreeOfParallelism = categories.Length }, i =>
            results[i] = PolicyWriter.Write(_folder, categories[i] + "=deny", Tray()));

        Assert.All(results, r => Assert.True(r.Ok, r.Message));
        using var doc = JsonDocument.Parse(File.ReadAllText(PolicyPath));
        var stored = doc.RootElement.GetProperty("categories").EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(categories.Order().ToList(), stored);
    }
}
