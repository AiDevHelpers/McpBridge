using System.Text.Json;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class PluginSettingsStoreTests : IDisposable
{
    private const string Plugin = "acme.files";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "plugin-settings-tests", Guid.NewGuid().ToString("N"));

    public PluginSettingsStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static readonly SettingDescriptor Name = new("name", SettingKind.Text, "Name", "A name.") { Scope = SettingScopeMode.GlobalAndRepo };
    private static readonly SettingDescriptor Count = new("count", SettingKind.Number, "Count", "How many.");
    private static readonly SettingDescriptor On = new("on", SettingKind.Toggle, "On", "On or off.");
    private static readonly SettingDescriptor Items = new("items", SettingKind.List, "Items", "Items.");
    private static readonly SettingDescriptor Token = new("token", SettingKind.Secret, "Token", "A token.");

    private static readonly SettingDescriptor Guard = new("guard", SettingKind.Toggle, "Guard", "Guards.")
    {
        Scope = SettingScopeMode.GlobalAndRepo,
        Security = SettingSecurity.GlobalOnly,
    };

    private string Global => Path.Combine(_root, "settings.json");

    private string Repo => Path.Combine(_root, "repo");

    private string RepoFile => Path.Combine(Repo, ".aidevhelpers", "config.json");

    private string Audit => Path.Combine(_root, "logs", "settings-audit.log");

    private PluginSettingsStore Store() => new(Global, Audit);

    [Fact]
    public void Values_are_typed_in_the_file_and_read_back_as_text()
    {
        var store = Store();
        store.Set(Plugin, Name, "x", null, "cli");
        store.Set(Plugin, Count, "3", null, "cli");
        store.Set(Plugin, On, "True", null, "cli");
        store.Set(Plugin, Items, """["a"]""", null, "cli");

        using var document = JsonDocument.Parse(File.ReadAllText(Global));
        var section = document.RootElement.GetProperty("plugins").GetProperty(Plugin);
        Assert.Equal(JsonValueKind.Number, section.GetProperty("count").ValueKind);
        Assert.Equal(JsonValueKind.True, section.GetProperty("on").ValueKind);
        Assert.Equal(JsonValueKind.Array, section.GetProperty("items").ValueKind);
        Assert.Equal("x", store.Find(Plugin, "name", null));
        Assert.Equal("3", store.Find(Plugin, "count", null));
        Assert.Equal("true", store.Find(Plugin, "on", null));
        Assert.Equal("""["a"]""", store.Find(Plugin, "items", null));
        Assert.Null(store.Find(Plugin, "name", Repo));
    }

    [Fact]
    public void Other_and_inactive_sections_keep_their_key_order_and_values()
    {
        File.WriteAllText(Global, """{"mine":1,"plugins":{"gone.plugin":{"z":"1","a":[2]},"acme.files":{"old":"kept"}}}""");

        Store().Set(Plugin, Name, "x", null, "cli");

        using var document = JsonDocument.Parse(File.ReadAllText(Global));
        Assert.Equal(1, document.RootElement.GetProperty("mine").GetInt32());
        var gone = document.RootElement.GetProperty("plugins").GetProperty("gone.plugin");
        Assert.Equal(["z", "a"], gone.EnumerateObject().Select(p => p.Name));
        Assert.Equal("kept", Store().Find(Plugin, "old", null));
    }

    [Fact]
    public void A_repo_value_is_stored_in_the_repo_file_only_when_the_setting_allows_it()
    {
        var store = Store();

        store.Set(Plugin, Name, "r", Repo, "cli");

        Assert.Equal("r", store.Find(Plugin, "name", Repo));
        Assert.Null(store.Find(Plugin, "name", null));
        Assert.True(File.Exists(RepoFile));
        Assert.Throws<PluginSettingException>(() => store.Set(Plugin, Count, "1", Repo, "cli"));
        Assert.Throws<PluginSettingException>(() => store.Set(Plugin, Guard, "true", Repo, "cli"));
    }

    [Fact]
    public void A_secret_or_an_invalid_value_is_never_written_or_echoed()
    {
        var store = Store();

        var secret = Assert.Throws<PluginSettingException>(() => store.Set(Plugin, Token, "hunter2", null, "cli"));
        var invalid = Assert.Throws<PluginSettingException>(() => store.Set(Plugin, Count, "hunter2", null, "cli"));

        Assert.DoesNotContain("hunter2", secret.Message + invalid.Message, StringComparison.Ordinal);
        Assert.Equal("PLG300", invalid.Code);
        Assert.False(File.Exists(Global));
    }

    [Fact]
    public void Reset_removes_only_that_key_and_its_emptied_section()
    {
        var store = Store();
        store.Set(Plugin, Name, "x", null, "cli");

        Assert.True(store.Reset(Plugin, Name, null, "cli"));
        Assert.False(store.Reset(Plugin, Name, null, "cli"));

        Assert.Equal("{}", File.ReadAllText(Global).Replace("\r", string.Empty, StringComparison.Ordinal).Trim());
    }

    [Fact]
    public void Problems_name_the_key_and_never_the_value()
    {
        File.WriteAllText(Global, """{"plugins":{"acme.files":{"count":"hunter2","token":"hunter2","extra":1}}}""");
        Directory.CreateDirectory(Path.GetDirectoryName(RepoFile)!);
        File.WriteAllText(RepoFile, """{"plugins":{"acme.files":{"count":5}}}""");

        var problems = Store().Check(Plugin, [Name, Count, Token], Repo);

        Assert.Equal(["count:PLG300", "token:PLG300", "count:PLG301"], problems.Select(p => $"{p.Key}:{p.Code}"));
        Assert.DoesNotContain(problems, p => p.Message.Contains("hunter2", StringComparison.Ordinal));
    }

    [Fact]
    public void A_file_that_cannot_be_read_gives_no_values_and_is_not_written()
    {
        File.WriteAllText(Global, "{ not json");

        Assert.Null(Store().Find(Plugin, "name", null));
        Assert.Throws<IOException>(() => Store().Set(Plugin, Name, "x", null, "cli"));
        Assert.Equal("{ not json", File.ReadAllText(Global));
    }

    [Fact]
    public void A_section_of_the_wrong_shape_is_not_replaced()
    {
        File.WriteAllText(Global, """{"plugins":5}""");

        Assert.Throws<IOException>(() => Store().Set(Plugin, Name, "x", null, "cli"));
        Assert.Equal("""{"plugins":5}""", File.ReadAllText(Global));
    }

    [Fact]
    public void Each_change_writes_one_audit_line_without_the_value()
    {
        var store = Store();

        store.Set(Plugin, Name, "hunter2", null, "cli\nforged");
        store.Reset(Plugin, Name, null, "cli");

        var lines = File.ReadAllLines(Audit);
        Assert.Equal(2, lines.Length);
        Assert.Contains("set plugin=acme.files key=name scope=global actor=cli forged", lines[0], StringComparison.Ordinal);
        Assert.Contains("reset plugin=acme.files key=name", lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", string.Join(' ', lines), StringComparison.Ordinal);
    }
}
