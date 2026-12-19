using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class HookMenuTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hookmenu-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void ParsesTheStatusReportOfTheInstaller()
    {
        const string json = "{\"settings\":\"x\",\"hooks\":[{\"name\":\"worktree-check\",\"event\":\"UserPromptSubmit\",\"installed\":true}]}";

        var hooks = HookMenu.Parse(json);

        var hook = Assert.Single(hooks);
        Assert.Equal("worktree-check", hook.Name);
        Assert.Equal("UserPromptSubmit", hook.Event);
        Assert.True(hook.Installed);
    }

    [Fact]
    public void AnErrorReportFromTheInstallerThrowsItsMessage()
    {
        var error = Assert.Throws<InvalidOperationException>(() => HookMenu.Parse("{\"error\":\"unknown action: nope\"}"));

        Assert.Equal("unknown action: nope", error.Message);
    }

    [Fact]
    public void OnlyReposThatShipTheInstallerAreListed()
    {
        var withInstaller = Path.Combine(_root, "with");
        var without = Path.Combine(_root, "without");
        Directory.CreateDirectory(Path.Combine(withInstaller, "scripts"));
        File.WriteAllText(Path.Combine(withInstaller, "scripts", "install-hooks.js"), "// installer");
        Directory.CreateDirectory(without);

        var repos = HookMenu.ReposWithInstaller([withInstaller, without, Path.Combine(_root, "missing")]);

        Assert.Equal([withInstaller], repos);
    }
}