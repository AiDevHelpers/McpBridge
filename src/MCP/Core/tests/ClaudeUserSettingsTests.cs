using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class ClaudeUserSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "claude-user-settings-" + Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_dir, ".claude", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Creates_file_with_built_in_allow_list_when_missing()
    {
        bool created = ClaudeUserSettings.SeedIfMissing(SettingsPath, NullLogger.Instance);

        Assert.True(created);
        JsonArray allow = JsonNode.Parse(File.ReadAllText(SettingsPath))!["permissions"]!["allow"]!.AsArray();
        List<string> entries = allow.Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(ClaudeUserSettings.BuiltInAllow, entries);
    }

    [Fact]
    public void Leaves_existing_file_untouched()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        const string existing = """{"model":"custom"}""";
        File.WriteAllText(SettingsPath, existing);

        bool created = ClaudeUserSettings.SeedIfMissing(SettingsPath, NullLogger.Instance);

        Assert.False(created);
        Assert.Equal(existing, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Allow_list_has_safe_tools_and_no_individual_self_tests()
    {
        Assert.Contains("mcp__AiDevHelpers__self_test_run_all", ClaudeUserSettings.BuiltInAllow);
        Assert.DoesNotContain("mcp__AiDevHelpers__script_run", ClaudeUserSettings.BuiltInAllow);
        Assert.DoesNotContain("mcp__AiDevHelpers__git_confirm", ClaudeUserSettings.BuiltInAllow);
        Assert.DoesNotContain("mcp__AiDevHelpers__git_plan", ClaudeUserSettings.BuiltInAllow);
        Assert.DoesNotContain("mcp__AiDevHelpers__run_elevated_script", ClaudeUserSettings.BuiltInAllow);
    }

    [Fact]
    public void Allow_list_includes_file_edit_so_edits_run_without_a_prompt()
    {
        Assert.Contains("mcp__AiDevHelpers__file_edit", ClaudeUserSettings.BuiltInAllow);
    }
}
