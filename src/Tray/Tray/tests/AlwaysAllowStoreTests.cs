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
    public void DamagedFileAllowsNothing()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");

        Assert.False(new AlwaysAllowStore(FilePath).Contains("container"));
    }
}

