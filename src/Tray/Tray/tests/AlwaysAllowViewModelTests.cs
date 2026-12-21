using System.IO;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class AlwaysAllowViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "always-allow-vm-" + Guid.NewGuid().ToString("N"));
    private readonly AlwaysAllowStore _store;

    public AlwaysAllowViewModelTests()
    {
        _store = new AlwaysAllowStore(Path.Combine(_folder, "always-allow.json"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void The_list_shows_every_saved_tool()
    {
        _store.Add("container");
        _store.Add("wsl");

        var model = new AlwaysAllowViewModel(_store);

        Assert.Equal(new[] { "container", "wsl" }, model.Rows.Select(row => row.Name));
        Assert.False(model.IsEmpty);
    }

    [Fact]
    public void Reset_removes_only_that_tool_and_the_list_updates()
    {
        _store.Add("container");
        _store.Add("wsl");
        var model = new AlwaysAllowViewModel(_store);

        model.Reset("container");

        Assert.Equal(new[] { "wsl" }, model.Rows.Select(row => row.Name));
        Assert.False(new AlwaysAllowStore(Path.Combine(_folder, "always-allow.json")).Contains("container"));
        Assert.True(new AlwaysAllowStore(Path.Combine(_folder, "always-allow.json")).Contains("wsl"));
    }

    [Fact]
    public void An_empty_list_is_empty_and_shows_the_empty_state_text()
    {
        var model = new AlwaysAllowViewModel(_store);

        Assert.Empty(model.Rows);
        Assert.True(model.IsEmpty);
        Assert.False(string.IsNullOrWhiteSpace(model.EmptyText));
        Assert.NotEqual("AllowedEmpty", model.EmptyText);
    }

    [Fact]
    public void Resetting_the_last_tool_leaves_the_empty_state()
    {
        _store.Add("container");
        var model = new AlwaysAllowViewModel(_store);

        model.Reset("container");

        Assert.Empty(model.Rows);
        Assert.True(model.IsEmpty);
    }
}
