using System.Reflection;
using System.Text.Json.Nodes;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class GlobalSettingsFormTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "global-settings-form-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public GlobalSettingsFormTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Load_uses_the_defaults_when_the_file_is_missing()
    {
        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal(SettingKeys.Defaults.Count, draft.Toggles.Count);
        Assert.Equal(SettingKeys.Defaults[SettingKeys.ContextClean], draft.Toggles[SettingKeys.ContextClean]);
        Assert.Equal(ModelBackends.SimpleModelServer, draft.Backend);
        Assert.Equal(ModelStrategies.Failover, draft.Strategy);
        Assert.Equal(string.Empty, draft.DraftModelType);
        Assert.Equal(string.Empty, draft.DifficultModelType);
        Assert.Equal(string.Empty, draft.PlanOrchestratorModelType);
    }

    [Fact]
    public void Load_reads_the_toggles_and_choices_from_the_file()
    {
        File.WriteAllText(_path, """
            {
              "intercepts.contextClean": false,
              "models.backend": "ollama",
              "ollama.strategy": "explicit",
              "codeWork.draftModelType": "fast-draft",
              "codeWork.difficultModelType": "deep"
            }
            """);

        var draft = new GlobalSettingsForm(_path).Load();

        Assert.False(draft.Toggles[SettingKeys.ContextClean]);
        Assert.Equal(ModelBackends.Ollama, draft.Backend);
        Assert.Equal(ModelStrategies.Explicit, draft.Strategy);
        Assert.Equal("fast-draft", draft.DraftModelType);
        Assert.Equal("deep", draft.DifficultModelType);
    }

    [Fact]
    public void Save_writes_the_form_and_keeps_keys_the_form_does_not_show()
    {
        File.WriteAllText(_path, """
            {
              "ollama.endpoints": [ { "name": "local", "url": "http://localhost:11434", "primary": true } ]
            }
            """);
        var form = new GlobalSettingsForm(_path);
        var draft = form.Load() with
        {
            Backend = ModelBackends.Ollama,
            Strategy = ModelStrategies.RoundRobin,
            DraftModelType = "fast-draft",
        };
        draft.Toggles[SettingKeys.DraftGuidance] = true;

        form.Save(draft);

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.True(saved[SettingKeys.DraftGuidance]!.GetValue<bool>());
        Assert.Equal("ollama", saved[SettingKeys.ModelsBackend]!.GetValue<string>());
        Assert.Equal("roundrobin", saved[SettingKeys.OllamaStrategy]!.GetValue<string>());
        Assert.Equal("fast-draft", saved[SettingKeys.CodeWorkDraftModelType]!.GetValue<string>());
        Assert.NotNull(saved[SettingKeys.OllamaEndpoints]);
    }

    [Fact]
    public void An_empty_model_type_clears_its_key()
    {
        File.WriteAllText(_path, """{ "codeWork.difficultModelType": "deep" }""");
        var form = new GlobalSettingsForm(_path);
        var draft = form.Load() with { DifficultModelType = "   " };

        form.Save(draft);

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.False(saved.ContainsKey(SettingKeys.CodeWorkDifficultModelType));
    }

    [Fact]
    public void Plan_orchestrator_type_is_read_from_its_key()
    {
        File.WriteAllText(_path, """{ "plan.orchestratorModelType": "plan-orchestrator" }""");

        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal("plan-orchestrator", draft.PlanOrchestratorModelType);
    }

    [Fact]
    public void Plan_orchestrator_type_is_saved_and_a_blank_value_clears_it()
    {
        File.WriteAllText(_path, "{}");
        var form = new GlobalSettingsForm(_path);

        form.Save(form.Load() with { PlanOrchestratorModelType = " planner " });
        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.Equal("planner", saved["plan.orchestratorModelType"]!.GetValue<string>());

        form.Save(form.Load() with { PlanOrchestratorModelType = "   " });
        saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.False(saved.ContainsKey(SettingKeys.PlanOrchestratorModelType));
    }

    [Fact]
    public void Every_global_setting_is_on_the_form_or_listed_as_left_out()
    {
        var known = typeof(SettingKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();
        var covered = GlobalSettingsForm.FormKeys.Concat(GlobalSettingsForm.NotOnForm)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(known, covered);
    }

    [Fact]
    public void Save_refuses_a_backend_or_strategy_outside_its_list()
    {
        var form = new GlobalSettingsForm(_path);

        Assert.Throws<ArgumentException>(() => form.Save(form.Load() with { Backend = "made-up" }));
        Assert.Throws<ArgumentException>(() => form.Save(form.Load() with { Strategy = "made-up" }));
    }
}
