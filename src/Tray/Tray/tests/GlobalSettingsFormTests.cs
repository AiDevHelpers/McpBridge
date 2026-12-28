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

    [Fact]
    public void Max_concurrent_units_loads_4_when_the_file_is_missing()
    {
        Assert.Equal(4, new GlobalSettingsForm(_path).Load().MaxConcurrentUnits);
    }

    [Fact]
    public void Max_concurrent_units_reads_a_stored_text_value()
    {
        File.WriteAllText(_path, """{ "plan.maxConcurrentUnits": "6" }""");

        Assert.Equal(6, new GlobalSettingsForm(_path).Load().MaxConcurrentUnits);
    }

    [Theory]
    [InlineData("\"9\"")]
    [InlineData("\"x\"")]
    [InlineData("6")]
    public void Max_concurrent_units_loads_4_for_a_stored_value_that_is_not_1_to_8_text(string json)
    {
        File.WriteAllText(_path, $$"""{ "plan.maxConcurrentUnits": {{json}} }""");

        Assert.Equal(4, new GlobalSettingsForm(_path).Load().MaxConcurrentUnits);
    }

    [Fact]
    public void Save_writes_max_concurrent_units_as_text()
    {
        File.WriteAllText(_path, "{}");
        var form = new GlobalSettingsForm(_path);

        form.Save(form.Load() with { MaxConcurrentUnits = 6 });

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.Equal("6", saved[SettingKeys.PlanMaxConcurrentUnits]!.GetValue<string>());
    }

    [Fact]
    public void Save_of_the_default_clears_max_concurrent_units_even_when_a_value_was_stored()
    {
        File.WriteAllText(_path, """{ "plan.maxConcurrentUnits": "6" }""");
        var form = new GlobalSettingsForm(_path);

        form.Save(form.Load() with { MaxConcurrentUnits = 4 });

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.False(saved.ContainsKey(SettingKeys.PlanMaxConcurrentUnits));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void Save_refuses_max_concurrent_units_outside_1_to_8_and_writes_nothing(int value)
    {
        const string original = """{ "plan.maxConcurrentUnits": "6" }""";
        File.WriteAllText(_path, original);
        var form = new GlobalSettingsForm(_path);

        Assert.Throws<ArgumentException>(() => form.Save(form.Load() with { MaxConcurrentUnits = value }));

        Assert.Equal(original, File.ReadAllText(_path));
    }

    [Fact]
    public void Load_shows_the_implementation_defaults_when_unset()
    {
        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal(SettingsResolver.DefaultImplementationPrompt, draft.ImplementationPrompt);
        Assert.Equal(SettingsResolver.DefaultImplementationReviewPrompt, draft.ImplementationReviewPrompt);
        Assert.Equal(PlanRechecks.Default, draft.RecheckLimit);
    }

    [Fact]
    public void Load_reads_the_implementation_prompts_and_recheck_limit()
    {
        File.WriteAllText(_path, """
            {
              "plan.implementationPrompt": "Convert it.",
              "plan.implementationReviewPrompt": "Review it.",
              "plan.reviewRecheckLimit": "7"
            }
            """);

        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal("Convert it.", draft.ImplementationPrompt);
        Assert.Equal("Review it.", draft.ImplementationReviewPrompt);
        Assert.Equal(7, draft.RecheckLimit);
    }

    [Fact]
    public void Saving_the_implementation_defaults_writes_none_of_the_new_keys()
    {
        File.WriteAllText(_path, "{}");
        var form = new GlobalSettingsForm(_path);

        form.Save(form.Load());

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.False(saved.ContainsKey(SettingKeys.ImplementationPrompt));
        Assert.False(saved.ContainsKey(SettingKeys.ImplementationReviewPrompt));
        Assert.False(saved.ContainsKey(SettingKeys.ReviewRecheckLimit));
    }

    [Fact]
    public void A_changed_recheck_limit_is_saved_as_text()
    {
        File.WriteAllText(_path, "{}");
        var form = new GlobalSettingsForm(_path);

        form.Save(form.Load() with { RecheckLimit = 7 });

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.Equal("7", saved[SettingKeys.ReviewRecheckLimit]!.GetValue<string>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void Save_refuses_a_recheck_limit_outside_1_to_10_and_writes_nothing(int value)
    {
        const string original = """{ "plan.reviewRecheckLimit": "7" }""";
        File.WriteAllText(_path, original);
        var form = new GlobalSettingsForm(_path);

        Assert.Throws<ArgumentException>(() => form.Save(form.Load() with { RecheckLimit = value }));

        Assert.Equal(original, File.ReadAllText(_path));
    }

    [Fact]
    public void A_changed_implementation_prompt_is_saved_and_a_blank_one_clears_it()
    {
        File.WriteAllText(_path, "{}");
        var form = new GlobalSettingsForm(_path);

        form.Save(form.Load() with { ImplementationPrompt = "  Convert it.  " });
        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.Equal("Convert it.", saved[SettingKeys.ImplementationPrompt]!.GetValue<string>());

        form.Save(form.Load() with { ImplementationPrompt = "   " });
        saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.False(saved.ContainsKey(SettingKeys.ImplementationPrompt));
    }
}
