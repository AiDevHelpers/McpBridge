using System.IO;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class AlwaysAllowStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "always-allow-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_folder, "always-allow.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void NothingIsAllowedWhenNoFileExists()
    {
        Assert.False(new AlwaysAllowStore(FilePath).Contains("container"));
    }

    [Fact]
    public void AddedToolIsAllowedInAnyCase()
    {
        var store = new AlwaysAllowStore(FilePath);
        store.Add("container");

        Assert.True(store.Contains("CONTAINER"));
        Assert.False(store.Contains("wsl"));
    }

    [Fact]
    public void ARequestAboutOneThingIsNeverCoveredByAStoredChoice()
    {
        var store = new AlwaysAllowStore(FilePath);
        store.Add("extension_add_confirm");
        var about = new AiDevHelpers.MCP.Core.Services.ApprovalRequest("n", "extension_add_confirm", "h", DateTime.UtcNow,
            Subject: new("Named Tool 1.2.0", "Does a thing.", "VisualStudio Pub.Named"));

        Assert.False(store.Covers(about));
        Assert.True(store.Covers(about with { Subject = null }));
    }

    [Fact]
    public void ChoicePersistsAcrossStoreInstances()
    {
        new AlwaysAllowStore(FilePath).Add("container");

        Assert.True(new AlwaysAllowStore(FilePath).Contains("container"));
    }

    [Fact]
    public void ClearRemovesEveryTool()
    {
        var store = new AlwaysAllowStore(FilePath);
        store.Add("container");
        store.Add("wsl");
        store.Clear();

        Assert.False(store.Contains("container"));
        Assert.False(new AlwaysAllowStore(FilePath).Contains("wsl"));
    }

    [Fact]
    public async Task AddWaitsWhileAnotherProcessHoldsTheFile()
    {
        var store = new AlwaysAllowStore(FilePath);
        store.Add("container");
        using var hold = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(100);
            hold.Dispose();
        });

        store.Add("wsl");

        await release;
        Assert.True(new AlwaysAllowStore(FilePath).Contains("wsl"));
    }

    [Fact]
    public void DamagedFileAllowsNothing()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");

        Assert.False(new AlwaysAllowStore(FilePath).Contains("container"));
    }

    [Fact]
    public void ListReturnsSavedToolsInOrder()
    {
        var store = new AlwaysAllowStore(FilePath);
        store.Add("container");
        store.Add("wsl");

        Assert.Equal(new[] { "container", "wsl" }, store.List());
    }

    [Fact]
    public void ResetRemovesOnlyThatTool()
    {
        var store = new AlwaysAllowStore(FilePath);
        store.Add("container");
        store.Add("wsl");
        store.Reset("CONTAINER");

        Assert.False(store.Contains("container"));
        Assert.True(new AlwaysAllowStore(FilePath).Contains("wsl"));
    }

    [Fact]
    public void ResetOfAnUnknownToolChangesNothing()
    {
        var store = new AlwaysAllowStore(FilePath);
        store.Add("container");
        store.Reset("nope");

        Assert.Equal(new[] { "container" }, store.List());
    }
}

