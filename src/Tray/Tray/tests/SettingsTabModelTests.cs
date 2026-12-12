using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SettingsTabModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "settings-tab-tests", Guid.NewGuid().ToString("N"));

    public SettingsTabModelTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Global => Path.Combine(_root, "global", "config.json");

    private static SettingRow Row(SettingsTabModel model, string key) => model.Rows().Single(row => row.Key == key);

    [Fact]
    public void A_skills_toggle_marks_a_restart_pending()
    {
        var model = new SettingsTabModel(Global, repoRoot: null);
        Assert.False(model.RestartPending);

        model.Apply(SettingKeys.SkillProcessTools, ToggleState.Off);

        Assert.True(model.RestartPending);
    }

    [Fact]
    public void An_intercept_toggle_does_not_mark_a_restart()
    {
        var model = new SettingsTabModel(Global, repoRoot: null);

        model.Apply(SettingKeys.ContextClean, ToggleState.Off);

        Assert.False(model.RestartPending);
    }

    [Fact]
    public void Global_scope_writes_the_global_file()
    {
        var model = new SettingsTabModel(Global, repoRoot: null);

        model.Apply(SettingKeys.ContextClean, ToggleState.Off);

        Assert.Equal(Global, model.TargetPath);
        Assert.False(SettingsFile.Load(Global).Values[SettingKeys.ContextClean]);
    }

    [Fact]
    public void Repo_scope_writes_the_repo_file_and_leaves_global_alone()
    {
        var repo = Path.Combine(_root, "repo-a");
        var model = new SettingsTabModel(Global, repo);

        model.Apply(SettingKeys.ContextClean, ToggleState.Off);

        Assert.Equal(SettingsLocations.Repo(repo), model.TargetPath);
        Assert.False(SettingsFile.Load(SettingsLocations.Repo(repo)).Values[SettingKeys.ContextClean]);
        Assert.False(File.Exists(Global));
    }

    [Fact]
    public void Rows_show_inherit_when_the_file_has_no_key_and_the_effective_value_from_the_layers_below()
    {
        var model = new SettingsTabModel(Global, Path.Combine(_root, "repo-b"));

        var row = Row(model, SettingKeys.ContextClean);

        Assert.Equal(ToggleState.Inherit, row.State);
        Assert.True(row.EffectiveValue);
    }

    [Fact]
    public void Inherit_removes_the_repo_override()
    {
        var repo = Path.Combine(_root, "repo-c");
        var model = new SettingsTabModel(Global, repo);
        model.Apply(SettingKeys.ContextClean, ToggleState.Off);
        Assert.False(Row(model, SettingKeys.ContextClean).EffectiveValue);

        model.Apply(SettingKeys.ContextClean, ToggleState.Inherit);

        Assert.Equal(ToggleState.Inherit, Row(model, SettingKeys.ContextClean).State);
        Assert.True(Row(model, SettingKeys.ContextClean).EffectiveValue);
    }

    [Fact]
    public void Global_off_shows_as_effective_in_a_repo_that_does_not_override_it()
    {
        new SettingsTabModel(Global, repoRoot: null).Apply(SettingKeys.DebuggerTelemetry, ToggleState.Off);

        var repoRow = Row(new SettingsTabModel(Global, Path.Combine(_root, "repo-d")), SettingKeys.DebuggerTelemetry);

        Assert.Equal(ToggleState.Inherit, repoRow.State);
        Assert.False(repoRow.EffectiveValue);
    }

    [Fact]
    public void Every_key_has_a_label_resource()
    {
        foreach (var key in SettingKeys.Defaults.Keys.Where(key => !SettingKeys.GlobalOnlyToggles.Contains(key)))
        {
            Assert.False(string.IsNullOrEmpty(SettingsTabModel.LabelResource(key)));
        }
    }
}

