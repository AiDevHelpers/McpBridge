using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins.Settings;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class StoredPluginValuesTests : IDisposable
{
    private static readonly SettingDescriptor Name = new("name", SettingKind.Text, "Name", "A name.") { Scope = SettingScopeMode.GlobalAndRepo };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "stored-plugin-values", Guid.NewGuid().ToString("N"));

    public StoredPluginValuesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private PluginSettingsStore Store() => new(Path.Combine(_root, "settings.json"), Path.Combine(_root, "audit.log"));

    private string Repo(string name)
    {
        var repo = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(Path.Combine(repo, "src"));
        return repo;
    }

    [Fact]
    public void A_global_file_anyone_can_write_is_not_read()
    {
        var repo = Repo("one");
        Store().Set("acme.files", Name, "global", null, "test");
        Store().Set("acme.files", Name, "local", repo, "test");

        using var values = new StoredPluginValues(Store(), _ => false, TimeSpan.FromMinutes(1));

        Assert.Null(values.Find("acme.files", "name", null));
        Assert.Equal("local", values.Find("acme.files", "name", repo));
    }

    [Fact]
    public async Task A_change_to_the_global_file_is_announced_until_the_listener_is_disposed()
    {
        using var values = new StoredPluginValues(Store(), _ => true, TimeSpan.FromMilliseconds(20));
        using var seen = new SemaphoreSlim(0);
        var listener = values.OnChanged("acme.files", () => seen.Release());

        Store().Set("acme.files", Name, "x", null, "test");
        Assert.True(await seen.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("x", values.Find("acme.files", "name", null));

        listener.Dispose();
        Store().Set("acme.files", Name, "y", null, "test");
        Assert.False(await seen.WaitAsync(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task Calls_running_together_each_get_their_own_repository()
    {
        var repos = new[] { Repo("one"), Repo("two") };
        using var both = new Barrier(2);

        var found = await Task.WhenAll(repos.Select(repo => Task.Run(() =>
        {
            ChatRequest.CurrentFolder = Path.Combine(repo, "src");
            both.SignalAndWait();
            return PluginHosting.CurrentRepository();
        })));

        Assert.Equal(repos, found);
    }
}
