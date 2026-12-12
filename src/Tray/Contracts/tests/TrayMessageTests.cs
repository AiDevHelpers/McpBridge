using AiDevHelpers.Tray.Contracts;
using Xunit;

namespace AiDevHelpers.Tray.Contracts.Tests;

public sealed class ComponentVersionStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "adh-versions-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void WriteThenRead_KeepsTheVersionAndTime()
    {
        var when = new DateTime(2026, 12, 2, 9, 30, 0, DateTimeKind.Utc);
        ComponentVersionStore.Write(_folder, "SimpleModelServer", "0.1.0", when);

        var record = Assert.Single(ComponentVersionStore.ReadAll(_folder));
        Assert.Equal("SimpleModelServer", record.Component);
        Assert.Equal("0.1.0", record.Version);
        Assert.Equal(when, record.ReportedUtc);
    }

    [Fact]
    public void Write_ReplacesTheEarlierVersion()
    {
        ComponentVersionStore.Write(_folder, "vscode", "1.0.0", DateTime.UtcNow);
        ComponentVersionStore.Write(_folder, "vscode", "1.1.0", DateTime.UtcNow);

        var record = Assert.Single(ComponentVersionStore.ReadAll(_folder));
        Assert.Equal("1.1.0", record.Version);
    }

    [Fact]
    public void ReadAll_SkipsAFileThatDoesNotParse()
    {
        ComponentVersionStore.Write(_folder, "visualstudio", "2.0.0", DateTime.UtcNow);
        File.WriteAllText(Path.Combine(_folder, "broken.json"), "{not json");

        var record = Assert.Single(ComponentVersionStore.ReadAll(_folder));
        Assert.Equal("visualstudio", record.Component);
    }

    [Fact]
    public void ReadAll_IsEmptyWhenTheFolderIsMissing()
    {
        Assert.Empty(ComponentVersionStore.ReadAll(_folder));
    }

    [Fact]
    public void KeyFor_DropsCharactersThatCouldEscapeTheFolder()
    {
        Assert.Equal("vscode", ComponentVersionStore.KeyFor("VS Code/../"));
    }

    [Fact]
    public void KeyFor_RefusesANameWithNoLettersOrDigits()
    {
        Assert.Throws<ArgumentException>(() => ComponentVersionStore.KeyFor("../"));
    }
}


public sealed class TrayMessageTests
{
    [Fact]
    public void Quit_RoundTrips()
    {
        var line = TrayMessage.Format(TrayVerb.Quit, "S-1-5-21-1", 7);

        var parsed = TrayMessage.Parse(line);

        Assert.Equal(new TrayMessage(TrayVerb.Quit, "S-1-5-21-1", 7), parsed);
    }

    [Fact]
    public void Started_RoundTrips()
    {
        var parsed = TrayMessage.Parse(TrayMessage.Format(TrayVerb.Started, "S-1-5-21-1", 3));

        Assert.Equal(TrayVerb.Started, parsed!.Verb);
    }

    [Theory]
    [InlineData("shutdown S-1-5-21-1 7")]
    [InlineData("quit")]
    [InlineData("quit S-1-5-21-1 notanumber")]
    [InlineData("")]
    public void UnknownOrMalformed_IsRejected(string line)
    {
        Assert.Null(TrayMessage.Parse(line));
    }
}
