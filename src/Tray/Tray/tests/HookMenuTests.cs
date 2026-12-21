using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class HookMenuTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "hookmenu-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, recursive: true);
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
    public void TheInstallerIsTheSharedCopyInTheUsersClaudeFolder()
    {
        Assert.Equal(Path.Combine(_home, ".claude", "hooks", "install-hooks.js"), HookMenu.InstallerPath(_home));
    }

    [Fact]
    public void HooksAreNotInstalledUntilTheSharedCopyExists()
    {
        Assert.False(HookMenu.IsInstalled(_home));

        Directory.CreateDirectory(Path.Combine(_home, ".claude", "hooks"));
        File.WriteAllText(HookMenu.InstallerPath(_home), "// installer");

        Assert.True(HookMenu.IsInstalled(_home));
    }
}
