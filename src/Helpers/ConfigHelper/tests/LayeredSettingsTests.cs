using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class LayeredSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "layered-" + Guid.NewGuid().ToString("N"));

    private static readonly SettingDescriptor[] Plugin =
    [
        new("color", SettingKind.Text, "Color", "A color.") { Scope = SettingScopeMode.GlobalAndRepo, Default = "red" },
        new("admin", SettingKind.Text, "Admin", "Global only.") { Scope = SettingScopeMode.GlobalAndRepo, Security = SettingSecurity.GlobalOnly },
        new("machine", SettingKind.Text, "Machine", "Global scope."),
        new("token", SettingKind.Secret, "Token", "A secret.") { Scope = SettingScopeMode.GlobalAndRepo },
        new("safe", SettingKind.Toggle, "Safe", "Tighten only.") { Scope = SettingScopeMode.GlobalAndRepo, Security = SettingSecurity.TightenOnly, Default = "false" },
    ];

    private string Repo => Path.Combine(_root, "repo");

    private string Global => Path.Combine(_root, "settings.json");

    private PluginSettingsStore Store() => new(Global, Path.Combine(_root, "audit.log"));

    private LayeredSettings Open(string? repository, bool globalProtected = true) =>
        LayeredSettings.ForPlugin(Store(), "acme.x", Plugin, repository, "test", _ => globalProtected);

    public LayeredSettingsTests() => Directory.CreateDirectory(Path.Combine(_root, "repo"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void CustomizeCopiesTheInheritedValueWhichThenStaysWhenTheGlobalOneChanges()
    {
        Open(null).Set("color", "blue");
        var repo = Open(Repo);
        Assert.Equal((OverrideState.Inherited, "blue", SettingSource.Global), (repo.Row("color").State, repo.Row("color").Value, repo.Row("color").Source));

        Assert.True(repo.Customize("color"));
        Open(null).Set("color", "green");

        var row = repo.Row("color");
        Assert.Equal((OverrideState.Custom, "blue", "green", SettingSource.Repo), (row.State, row.Value, row.InheritedValue, row.Source));
        Assert.False(repo.Customize("color"));

        repo.Reset("color");

        Assert.Equal((OverrideState.Inherited, "green"), (repo.Row("color").State, repo.Row("color").Value));
        Assert.Null(Store().Find("acme.x", "color", Repo));
    }

    [Fact]
    public void ARepoIsNotOfferedGlobalOnlyOrSecretKeys()
    {
        Assert.Equal(["color", "safe"], Open(Repo).Rows().Select(r => r.Descriptor.Key));
        Assert.Equal(["color", "admin", "machine", "safe"], Open(null).Rows().Select(r => r.Descriptor.Key));
        Assert.Throws<PluginSettingException>(() => Open(Repo).Set("admin", "x"));
    }

    [Fact]
    public void ARepoCannotLoosenAndACopyWithNothingToCopyDoesNothing()
    {
        Open(null).Set("safe", "true");

        Assert.Throws<PluginSettingException>(() => Open(Repo).Set("safe", "false"));
        Assert.False(File.Exists(PluginSettingsStore.RepoPathIn(Repo)));
        Assert.False(Open(null).Customize("machine"));
    }

    [Fact]
    public void AnUnprotectedGlobalFileDoesNotCount()
    {
        Open(null).Set("color", "blue");

        Assert.Equal("red", Open(null, globalProtected: false).Row("color").Value);
    }

    [Fact]
    public void TheBuiltInKeysAndDefaultsAreUnchanged()
    {
        var actual = CoreSettings.Descriptors.ToDictionary(d => d.Key, d => d.Default);

        Assert.Equal("true", actual["intercepts.contextClean"]);
        Assert.Equal("false", actual["intercepts.draftGuidance"]);
        Assert.Equal("true", actual["intercepts.debuggerTelemetry"]);
        Assert.Equal("true", actual["skills.instructionStore"]);
        Assert.Equal("true", actual["skills.adaptiveContext"]);
        Assert.Equal("true", actual["skills.processTools"]);
        Assert.Equal("true", actual["skills.wslTools"]);
        Assert.Equal("false", actual["codeWork.enabled"]);
        Assert.Equal("failover", actual["ollama.strategy"]);
        Assert.Equal("plan-orchestrator", actual["plan.orchestratorModelType"]);
        Assert.Equal("4", actual["plan.maxConcurrentUnits"]);
        Assert.Equal("4", actual["plan.reviewRecheckLimit"]);
        Assert.Equal(20, actual.Count);
    }

    [Fact]
    public void ABuiltInValueWrittenHereIsWhatTheResolverReads()
    {
        var core = CoreSettings.Open(Global, null);
        core.Set("skills.wslTools", "false");
        core.Set("plan.reviewRecheckLimit", "7");

        var resolver = new SettingsResolver(Global, null);
        Assert.False(resolver.IsEnabled("skills.wslTools"));
        Assert.Equal(7, resolver.ReviewRecheckLimit());
        Assert.Throws<PluginSettingException>(() => core.Set("plan.reviewRecheckLimit", "11"));
        Assert.Throws<PluginSettingException>(() => core.Set("review.requestTemplate", "no placeholders"));
    }

    [Fact]
    public void ABlankRepoPromptIsNotAnOverride()
    {
        var path = SettingsLocations.Repo(Repo);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"review.prompt":"  "}""");

        Assert.Equal(OverrideState.Inherited, CoreSettings.Open(Global, Repo).Row("review.prompt").State);
    }
}
