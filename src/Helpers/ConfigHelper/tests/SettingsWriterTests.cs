using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class SettingsWriterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "settings-writer-tests", Guid.NewGuid().ToString("N"));

    public SettingsWriterTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Set_writes_the_value_and_the_resolver_reads_it_back()
    {
        var path = Path.Combine(_root, ".aidevhelpers", "config.json");

        SettingsWriter.Set(path, SettingKeys.ContextClean, false);

        Assert.False(new SettingsResolver(Path.Combine(_root, "none.json"), path).IsEnabled(SettingKeys.ContextClean));
    }

    [Fact]
    public void Set_keeps_other_valid_keys()
    {
        var path = Path.Combine(_root, "config.json");
        SettingsWriter.Set(path, SettingKeys.ContextClean, false);

        SettingsWriter.Set(path, SettingKeys.DebuggerTelemetry, false);

        var values = SettingsFile.Load(path).Values;
        Assert.False(values[SettingKeys.ContextClean]);
        Assert.False(values[SettingKeys.DebuggerTelemetry]);
    }

    [Fact]
    public void Clear_removes_the_override()
    {
        var path = Path.Combine(_root, "config.json");
        SettingsWriter.Set(path, SettingKeys.ContextClean, false);

        SettingsWriter.Clear(path, SettingKeys.ContextClean);

        Assert.False(SettingsFile.Load(path).Values.ContainsKey(SettingKeys.ContextClean));
    }

    [Fact]
    public void Unknown_key_is_rejected_and_nothing_is_written()
    {
        var path = Path.Combine(_root, "config.json");

        Assert.Throws<ArgumentException>(() => SettingsWriter.Set(path, "intercepts.nope", true));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_corrupt_file_is_replaced_with_valid_json()
    {
        var path = Path.Combine(_root, "config.json");
        File.WriteAllText(path, "{ not json");

        SettingsWriter.Set(path, SettingKeys.ContextClean, false);

        Assert.Empty(SettingsFile.Load(path).Problems);
        Assert.False(SettingsFile.Load(path).Values[SettingKeys.ContextClean]);
    }

    [Fact]
    public void No_temp_file_is_left_behind()
    {
        var path = Path.Combine(_root, "config.json");

        SettingsWriter.Set(path, SettingKeys.ContextClean, true);

        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }
}

