using System.Text.Json.Nodes;
using AiDevHelpers.MCP.Core.Hooks;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Hooks;

public sealed class ClaudeCodeHookInstallerTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "adh-hooks-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, true);
        }
    }

    private string SettingsPath => Path.Combine(_home, "settings.json");

    private string HookPath => Path.Combine(_home, "hooks", "no-continue-question.js");

    private ClaudeCodeHookInstaller Installer(bool node = true) => new(_home, () => node);

    private JsonArray StopGroups() => JsonNode.Parse(File.ReadAllText(SettingsPath))!["hooks"]!["Stop"]!.AsArray();

    [Fact]
    public void FirstClaudeCodeCall_WritesTheHookAndRegistersIt()
    {
        Installer().EnsureInstalled("claude-code");

        Assert.Contains("stop_hook_active", File.ReadAllText(HookPath));
        var command = StopGroups()[0]!["hooks"]![0]!["command"]!.GetValue<string>();
        Assert.Equal($"node \"{HookPath.Replace('\\', '/')}\"", command);
    }

    [Fact]
    public void ExistingSettings_AreKeptAndBackedUp()
    {
        Directory.CreateDirectory(_home);
        const string before = """{"model":"x","hooks":{"Stop":[{"hooks":[{"type":"command","command":"node other.js"}]}]}}""";
        File.WriteAllText(SettingsPath, before);

        Installer().EnsureInstalled("claude-code");

        Assert.Equal("x", JsonNode.Parse(File.ReadAllText(SettingsPath))!["model"]!.GetValue<string>());
        Assert.Equal(2, StopGroups().Count);
        Assert.Equal(before, File.ReadAllText(SettingsPath + ".bak"));
    }

    [Fact]
    public void AfterTheFirstInstall_ARemovedHookStaysRemoved()
    {
        Installer().EnsureInstalled("claude-code");
        File.WriteAllText(SettingsPath, "{}");

        Installer().EnsureInstalled("claude-code");

        Assert.Equal("{}", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void AnOlderHookFile_IsUpdated_WithoutReRegistering()
    {
        Installer().EnsureInstalled("claude-code");
        File.WriteAllText(HookPath, "// old");
        File.WriteAllText(SettingsPath, "{}");

        Installer().EnsureInstalled("claude-code");

        Assert.Contains("stop_hook_active", File.ReadAllText(HookPath));
        Assert.Equal("{}", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void AnAlreadyRegisteredHook_IsNotAddedTwice()
    {
        Directory.CreateDirectory(_home);
        File.WriteAllText(SettingsPath, """{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"node \"C:/x/hooks/no-continue-question.js\""}]}]}}""");

        Installer().EnsureInstalled("claude-code");

        Assert.Single(StopGroups());
    }

    [Theory]
    [InlineData("visual-studio", true)]
    [InlineData(null, true)]
    [InlineData("claude-code", false)]
    public void OtherClient_OrNoNode_InstallsNothing(string? client, bool node)
    {
        Installer(node).EnsureInstalled(client);

        Assert.False(Directory.Exists(_home));
    }

    [Fact]
    public void UnreadableSettings_AreLeftAlone()
    {
        Directory.CreateDirectory(_home);
        File.WriteAllText(SettingsPath, "not json");

        Installer().EnsureInstalled("claude-code");

        Assert.Equal("not json", File.ReadAllText(SettingsPath));
    }
}
