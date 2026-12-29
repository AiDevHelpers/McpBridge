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
    public async Task A_briefly_locked_file_is_written_after_the_lock_clears()
    {
        var path = Path.Combine(_root, ".aidevhelpers", "config.json");
        SettingsWriter.Set(path, SettingKeys.ContextClean, false);

        // Another reader holds the file without FileShare.Delete, as a scanner or a viewer can.
        using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var release = Task.Run(async () =>
            {
                await Task.Delay(150);
                reader.Dispose();
            });

            SettingsWriter.Set(path, SettingKeys.ContextClean, true);
            await release;
        }

        Assert.True(new SettingsResolver(Path.Combine(_root, "none.json"), path).IsEnabled(SettingKeys.ContextClean));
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
    public void A_corrupt_file_is_never_written_over()
    {
        var path = Path.Combine(_root, "config.json");
        foreach (var content in new[] { "{ not json", "{ // mine\n }", "{ \"context.clean\": true, }", "[1]" })
        {
            File.WriteAllText(path, content);

            Assert.Throws<IOException>(() => SettingsWriter.Set(path, SettingKeys.ContextClean, false));
            Assert.Throws<IOException>(() => SettingsWriter.Clear(path, SettingKeys.ContextClean));

            Assert.Equal(content, File.ReadAllText(path));
        }
    }

    [Fact]
    public void A_locked_file_is_not_written_over()
    {
        var path = Path.Combine(_root, "config.json");
        File.WriteAllText(path, "{}");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<IOException>(() => SettingsWriter.Set(path, SettingKeys.ContextClean, false));
        }

        Assert.Equal("{}", File.ReadAllText(path));
    }

    [Fact]
    public void A_plugins_section_is_not_a_problem_and_survives_a_write()
    {
        var path = Path.Combine(_root, "config.json");
        File.WriteAllText(path, """{ "plugins": { "acme.files": { "b": "2", "a": [ 1 ] } } }""");
        Assert.Empty(SettingsFile.Load(path).Problems);

        SettingsWriter.Set(path, SettingKeys.ContextClean, false);

        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var section = document.RootElement.GetProperty("plugins").GetProperty("acme.files");
        Assert.Equal(["b", "a"], section.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void Toggle_writes_keep_the_ollama_and_backend_values()
    {
        var path = Path.Combine(_root, "config.json");
        File.WriteAllText(path, """
            {
              "ollama.endpoints": [ { "name": "main", "url": "http://h:11434", "primary": true } ],
              "ollama.strategy": "roundrobin",
              "models.backend": "ollama"
            }
            """);

        SettingsWriter.Set(path, SettingKeys.ContextClean, false);

        Assert.Equal("roundrobin", SettingsFile.LoadStrategy(path));
        Assert.Equal("ollama", SettingsFile.LoadText(path, SettingKeys.ModelsBackend));
        Assert.Single(SettingsFile.LoadEndpoints(path).Endpoints!);
        Assert.False(SettingsFile.Load(path).Values[SettingKeys.ContextClean]);
    }

    [Fact]
    public void Clear_on_a_text_key_removes_only_that_key()
    {
        var path = Path.Combine(_root, "config.json");
        SettingsWriter.SetText(path, SettingKeys.ModelsBackend, "ollama");
        SettingsWriter.SetText(path, SettingKeys.OllamaStrategy, "explicit");

        SettingsWriter.Clear(path, SettingKeys.ModelsBackend);

        Assert.Null(SettingsFile.LoadText(path, SettingKeys.ModelsBackend));
        Assert.Equal("explicit", SettingsFile.LoadStrategy(path));
    }

    [Fact]
    public async Task Concurrent_writers_lose_no_key()
    {
        var path = Path.Combine(_root, "config.json");
        var keys = SettingKeys.Defaults.Keys.ToArray();

        for (var round = 0; round < 10; round++)
        {
            File.Delete(path);
            await Task.WhenAll(keys.Select(key => Task.Run(() => SettingsWriter.Set(path, key, false))));

            Assert.Equal(keys.Length, SettingsFile.Load(path).Values.Count);
        }

        Assert.Equal([path], Directory.GetFiles(_root));
    }

    [Fact]
    public void No_temp_file_is_left_behind()
    {
        var path = Path.Combine(_root, "config.json");

        SettingsWriter.Set(path, SettingKeys.ContextClean, true);

        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }
}

