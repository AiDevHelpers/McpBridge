using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins;
using AiDevHelpers.Plugins.Settings;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class PluginsTabModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "plugins-tab-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _elevated = [];
    private readonly Dictionary<string, ToolMode> _modes = new() { ["acme.x"] = ToolMode.Allow };

    private string Schema => Path.Combine(_root, "schema.json");

    private static SettingsOwner Owner(string state = "loaded") => new(
        "acme.x", "X", state,
        [new SettingDescriptor("color", SettingKind.Text, "Color", "A color.") { Scope = SettingScopeMode.GlobalAndRepo, Default = "red" }],
        [],
        [new PolicyItemDescriptor("wipe", "Wipe", "Wipes.", ToolMode.Request, DangerLevel.High)]);

    public PluginsTabModelTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "repo"));
        SettingsSchema.Create([Owner()]).Write(Schema);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private PluginsTabModel Model(string? repo) => new(
        Schema,
        new PluginSettingsStore(Path.Combine(_root, "settings.json"), Path.Combine(_root, "audit.log")),
        _ => true,
        () => _modes,
        repo,
        arguments =>
        {
            _elevated.Add(string.Join(' ', arguments));
            return Task.FromResult((true, string.Empty));
        });

    [Fact]
    public async Task AGlobalChangeGoesThroughTheElevatedCommandAndARepoChangeDoesNot()
    {
        var owner = Assert.Single(Model(null).Plugins());

        await Model(null).SaveAsync(owner, "color", "blue");
        await Model(null).ResetAsync(owner, "color");
        var repo = Model(Path.Combine(_root, "repo"));
        Assert.True((await repo.SaveAsync(owner, "color", "green")).Ok);

        Assert.Equal(["plugins config set acme.x color blue", "plugins config reset acme.x color"], _elevated);
        Assert.Equal((OverrideState.Custom, "green"), (repo.Rows(owner)[0].State, repo.Rows(owner)[0].Value));
        Assert.False(File.Exists(Path.Combine(_root, "settings.json")));
    }

    [Theory]
    [InlineData("loaded", ToolMode.Allow, true)]
    [InlineData("loaded", ToolMode.Deny, false)]
    [InlineData("DeniedByPolicy", ToolMode.Allow, false)]
    public void ButtonsRunOnlyForALoadedPluginThatIsNotDenied(string state, ToolMode mode, bool runs)
    {
        _modes["acme.x"] = mode;

        Assert.Equal(runs, Model(null).CanRun(Owner(state)));
    }

    [Fact]
    public void APolicyRowShowsItsDefaultUntilThePolicySetsIt()
    {
        Assert.Equal(ToolMode.Request, Model(null).PolicyRows(Owner())[0].Current);

        _modes["acme.x/wipe"] = ToolMode.Deny;

        Assert.Equal(("acme.x/wipe", ToolMode.Deny), (Model(null).PolicyRows(Owner())[0].Key, Model(null).PolicyRows(Owner())[0].Current));
    }
}
