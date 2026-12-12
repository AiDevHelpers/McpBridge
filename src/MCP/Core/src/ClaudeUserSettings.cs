using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.MCP.Core;

/// <summary>
///     Creates the user-level Claude Code settings file (<c>~/.claude/settings.json</c>) with the
///     built-in allow list of safe AiDevHelpers tools when the MCP starts and the file does not exist.
///     An existing file is never changed.
/// </summary>
public static class ClaudeUserSettings
{
    /// <summary>Read-only, test-run and file-edit tools that Claude Code may run without asking. Every other tool keeps asking.</summary>
    public static readonly IReadOnlyList<string> BuiltInAllow =
    [
        "mcp__AiDevHelpers__file_edit",
        "mcp__AiDevHelpers__self_test_run_all",
        "mcp__AiDevHelpers__self_test_status",
        "mcp__AiDevHelpers__self_test_list",
        "mcp__AiDevHelpers__self_test_read",
        "mcp__AiDevHelpers__test_failures",
        "mcp__AiDevHelpers__git_status",
        "mcp__AiDevHelpers__git_diff",
    ];

    /// <summary>The user-level Claude Code settings file.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    /// <summary>
    ///     Writes <paramref name="settingsPath" /> with the built-in allow list when it does not exist.
    ///     Returns <c>true</c> when the file was created. Best-effort: an I/O failure is logged and returns <c>false</c>.
    /// </summary>
    public static bool SeedIfMissing(string settingsPath, ILogger logger)
    {
        if (File.Exists(settingsPath))
        {
            return false;
        }

        try
        {
            string? dir = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            JsonObject root = new()
            {
                ["permissions"] = new JsonObject
                {
                    ["allow"] = new JsonArray(BuiltInAllow.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray()),
                },
            };

            File.WriteAllText(settingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Failed to create Claude Code settings at {Path}", settingsPath);
            return false;
        }
    }
}

/// <summary>Runs <see cref="ClaudeUserSettings.SeedIfMissing" /> once when the MCP host starts.</summary>
internal sealed class ClaudeUserSettingsSeeder(ILogger<ClaudeUserSettingsSeeder> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ClaudeUserSettings.SeedIfMissing(ClaudeUserSettings.DefaultPath, logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
