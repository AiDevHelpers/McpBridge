using AiDevHelpers.Plugins.Settings;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class SettingsResolverTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "settings-tests", Guid.NewGuid().ToString("N"));

    public SettingsResolverTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Write(string name, string json)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, json);
        return path;
    }

    private string Missing(string name) => Path.Combine(_root, name);

    [Fact]
    public void Moved_skill_toggles_default_on_when_no_file_exists()
    {
        var resolver = new SettingsResolver(Missing("skills-missing.json"), null);

        Assert.True(resolver.IsEnabled(SettingKeys.SkillAdaptiveContext));
        Assert.True(resolver.IsEnabled(SettingKeys.SkillProcessTools));
        Assert.True(resolver.IsEnabled(SettingKeys.SkillWslTools));
    }

    [Fact]
    public void Moved_skill_toggle_turned_off_in_repo_hides_only_that_skill()
    {
        var repo = Write("skills-repo.json", "{\"skills.wslTools\": false}");
        var resolver = new SettingsResolver(Missing("skills-global-missing.json"), repo);

        Assert.False(resolver.IsEnabled(SettingKeys.SkillWslTools));
        Assert.True(resolver.IsEnabled(SettingKeys.SkillProcessTools));
    }

    [Fact]
    public void CodeWork_is_off_by_default_when_no_global_file_exists()
    {
        var global = Missing("cw-missing.json");

        var resolver = new SettingsResolver(global, null);

        Assert.False(resolver.IsEnabled(SettingKeys.CodeWorkEnabled));
        Assert.Equal("draft", resolver.GlobalText(SettingKeys.CodeWorkDraftModelType, "draft"));
    }

    [Fact]
    public void CodeWork_global_values_apply()
    {
        var global = Write("cw-global.json", "{\"codeWork.enabled\":true,\"codeWork.draftModelType\":\"main\"}");

        var resolver = new SettingsResolver(global, null);

        Assert.True(resolver.IsEnabled(SettingKeys.CodeWorkEnabled));
        Assert.Equal("main", resolver.GlobalText(SettingKeys.CodeWorkDraftModelType, "draft"));
    }

    [Fact]
    public void WorktreeRoot_is_a_global_text_value_and_not_reported_as_unknown()
    {
        var global = Write("wt-root.json", "{\"worktree.root\":\"F:\\\\wt\"}");

        var resolver = new SettingsResolver(global, null);

        Assert.Equal("F:\\wt", resolver.GlobalText(SettingKeys.WorktreeRoot, string.Empty));
        Assert.Empty(resolver.Current().Problems);
    }

    [Fact]
    public void Model_types_load_from_the_global_file_and_skip_malformed_entries()
    {
        var global = Write("mt-global.json", "{\"modelServer.modelTypes\":{\"draft\":{\"target\":\"router\",\"model\":\"draft\"},\"bad\":{\"target\":3},\"main\":{\"target\":\"router\",\"model\":\"main\"}}}");
        var repo = Write("mt-repo.json", "{\"modelServer.modelTypes\":{\"draft\":{\"target\":\"chat\",\"model\":\"x\"}}}");

        var types = new SettingsResolver(global, repo).GlobalModelTypes();

        Assert.Equal(2, types.Count);
        Assert.Equal("router", types["draft"].Target);
        Assert.Equal("main", types["main"].Model);
        Assert.False(types.ContainsKey("bad"));
    }

    [Fact]
    public void Repo_endpoint_list_replaces_the_global_list()
    {
        var global = Write("g.json", "{\"ollama.endpoints\":[{\"name\":\"a\",\"url\":\"http://a:11434\",\"primary\":true,\"models\":[\"m1\"]},{\"name\":\"b\",\"url\":\"http://b:11434\"}]}");
        var repo = Write("r.json", "{\"ollama.endpoints\":[{\"name\":\"c\",\"url\":\"http://c:11434\"}]}");

        var resolver = new SettingsResolver(global, repo);
        var endpoints = resolver.OllamaEndpoints();

        var only = Assert.Single(endpoints);
        Assert.Equal("c", only.Name);
    }

    [Fact]
    public void Global_endpoint_list_applies_when_the_repo_has_none()
    {
        var global = Write("g2.json", "{\"ollama.endpoints\":[{\"name\":\"a\",\"url\":\"http://a:11434\",\"primary\":true,\"models\":[\"m1\"]}]}");
        var repo = Missing("r2.json");

        var endpoints = new SettingsResolver(global, repo).OllamaEndpoints();

        var a = Assert.Single(endpoints);
        Assert.True(a.Primary);
        Assert.Equal(new[] { "m1" }, a.Models);
    }

    [Fact]
    public void Invalid_endpoint_entries_are_reported_and_skipped()
    {
        var path = Write("bad.json", "{\"ollama.endpoints\":[{\"name\":\"\",\"url\":\"http://x\"},{\"name\":\"ok\",\"url\":\"http://ok:11434\"}]}");

        var layer = SettingsFile.LoadEndpoints(path);

        Assert.Equal("ok", Assert.Single(layer.Endpoints!).Name);
        Assert.Single(layer.Problems);
    }

    [Fact]
    public void Missing_files_give_defaults()
    {
        var snapshot = new SettingsResolver(Missing("g.json"), Missing("r.json")).Current();

        Assert.True(snapshot.Values[SettingKeys.ContextClean]);
        Assert.False(snapshot.Values[SettingKeys.DraftGuidance]);
        Assert.True(snapshot.Values[SettingKeys.DebuggerTelemetry]);
        Assert.True(snapshot.Values[SettingKeys.InstructionStore]);
        Assert.Empty(snapshot.Problems);
    }

    [Fact]
    public void Repo_file_turns_off_one_intercept_and_leaves_the_others_on()
    {
        var repo = Write("repo.json", "{\"intercepts.contextClean\": false}");

        var resolver = new SettingsResolver(Missing("g.json"), repo);

        Assert.False(resolver.IsEnabled(SettingKeys.ContextClean));
        Assert.True(resolver.IsEnabled(SettingKeys.DebuggerTelemetry));
    }

    [Fact]
    public void Repo_overrides_global_per_key()
    {
        var global = Write("g.json", "{\"intercepts.contextClean\": false, \"intercepts.debuggerTelemetry\": false}");
        var repo = Write("r.json", "{\"intercepts.contextClean\": true}");

        var resolver = new SettingsResolver(global, repo);

        Assert.True(resolver.IsEnabled(SettingKeys.ContextClean));
        Assert.False(resolver.IsEnabled(SettingKeys.DebuggerTelemetry));
    }

    [Fact]
    public void Another_repo_keeps_the_intercept_on()
    {
        var repoA = Write("a.json", "{\"intercepts.contextClean\": false}");
        var repoB = Missing("b.json");

        Assert.False(new SettingsResolver(Missing("g.json"), repoA).IsEnabled(SettingKeys.ContextClean));
        Assert.True(new SettingsResolver(Missing("g.json"), repoB).IsEnabled(SettingKeys.ContextClean));
    }

    [Fact]
    public void Invalid_json_is_ignored_and_reported()
    {
        var repo = Write("r.json", "{ not json");

        var snapshot = new SettingsResolver(Missing("g.json"), repo).Current();

        Assert.True(snapshot.Values[SettingKeys.ContextClean]);
        Assert.Single(snapshot.Problems);
    }

    [Fact]
    public void Unknown_key_and_non_boolean_value_are_reported_and_ignored()
    {
        var repo = Write("r.json", "{\"intercepts.nope\": true, \"intercepts.contextClean\": \"no\"}");

        var snapshot = new SettingsResolver(Missing("g.json"), repo).Current();

        Assert.True(snapshot.Values[SettingKeys.ContextClean]);
        Assert.Equal(2, snapshot.Problems.Count);
    }

    [Fact]
    public void Change_on_disk_is_picked_up_without_restart()
    {
        var repo = Write("r.json", "{\"intercepts.contextClean\": false}");
        var resolver = new SettingsResolver(Missing("g.json"), repo);
        Assert.False(resolver.IsEnabled(SettingKeys.ContextClean));

        File.WriteAllText(repo, "{\"intercepts.contextClean\": true}");
        File.SetLastWriteTimeUtc(repo, DateTime.UtcNow.AddSeconds(5));

        Assert.True(resolver.IsEnabled(SettingKeys.ContextClean));
    }

    [Fact]
    public void Explain_reports_the_layer_that_set_each_value()
    {
        var global = Write("g.json", "{\"intercepts.debuggerTelemetry\": false, \"intercepts.contextClean\": false}");
        var repo = Write("r.json", "{\"intercepts.contextClean\": true}");

        var rows = new SettingsResolver(global, repo).Explain().ToDictionary(row => row.Key);

        Assert.Equal(SettingSource.Repo, rows[SettingKeys.ContextClean].Source);
        Assert.True(rows[SettingKeys.ContextClean].Value);
        Assert.Equal(SettingSource.Global, rows[SettingKeys.DebuggerTelemetry].Source);
        Assert.False(rows[SettingKeys.DebuggerTelemetry].Value);
        Assert.Equal(SettingSource.Default, rows[SettingKeys.DraftGuidance].Source);
    }

    [Fact]
    public void Unknown_key_lookup_throws()
    {
        var resolver = new SettingsResolver(Missing("g.json"), null);

        Assert.Throws<ArgumentException>(() => resolver.IsEnabled("intercepts.nope"));
    }
}

