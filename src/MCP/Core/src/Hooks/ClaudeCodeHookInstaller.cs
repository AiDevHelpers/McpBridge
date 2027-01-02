using System.Text.Json;
using System.Text.Json.Nodes;
using AiDevHelpers.MCP.Core.Instructions;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.MCP.Core.Hooks;

/// <summary>
///     Installs the "no continue question" Stop hook into the user's Claude Code settings, once, on the first call from
///     Claude Code. A marker file records the install, so a hook the user removes stays removed.
/// </summary>
public sealed partial class ClaudeCodeHookInstaller
{
    private const string HookFile = "no-continue-question.js";
    private const string MarkerFile = ".aidevhelpers-stop-hook";

    private readonly string _claudeHome;
    private readonly Func<bool> _nodeAvailable;
    private readonly ILogger<ClaudeCodeHookInstaller>? _logger;
    private readonly Lock _gate = new();
    private bool _done;

    public ClaudeCodeHookInstaller(string claudeHome, Func<bool>? nodeAvailable = null, ILogger<ClaudeCodeHookInstaller>? logger = null)
    {
        _claudeHome = claudeHome;
        _nodeAvailable = nodeAvailable ?? NodeOnPath;
        _logger = logger;
    }

    /// <summary>Does nothing unless the caller is Claude Code and node can run the hook. Never throws.</summary>
    public void EnsureInstalled(string? clientName)
    {
        if (_done || !InstructionSyncResolver.IsClaudeCodeClient(clientName))
        {
            return;
        }

        lock (_gate)
        {
            if (_done)
            {
                return;
            }

            try
            {
                Install();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                if (_logger is not null)
                {
                    LogInstallFailed(_logger, _claudeHome, ex);
                }
            }

            _done = true;
        }
    }

    private void Install()
    {
        var hooksDir = Path.Combine(_claudeHome, "hooks");
        var marker = Path.Combine(hooksDir, MarkerFile);
        var hookPath = Path.Combine(hooksDir, HookFile);
        if (File.Exists(marker))
        {
            // Installed before: only a newer hook is written. A hook the user removed is not registered again.
            WriteHook(hookPath);
            return;
        }

        if (!_nodeAvailable())
        {
            return;
        }

        var settingsPath = Path.Combine(_claudeHome, "settings.json");
        var exists = File.Exists(settingsPath);

        // Parsed before anything is written: unreadable settings are left alone.
        var settings = exists ? JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject() : [];

        Directory.CreateDirectory(hooksDir);
        WriteHook(hookPath);

        var hooks = settings["hooks"] ??= new JsonObject();
        var stop = (hooks["Stop"] ??= new JsonArray()).AsArray();
        var registered = stop.Any(group => group?["hooks"] is JsonArray entries
            && entries.Any(entry => entry?["command"]?.GetValue<string>().Contains(HookFile, StringComparison.Ordinal) == true));
        if (!registered)
        {
            var command = $"node \"{hookPath.Replace('\\', '/')}\"";
            stop.Add(new JsonObject { ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command }) });
            if (exists)
            {
                File.Copy(settingsPath, settingsPath + ".bak", true);
            }

            File.WriteAllText(settingsPath, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            if (_logger is not null)
            {
                LogInstalled(_logger, settingsPath);
            }
        }

        File.WriteAllText(marker, string.Empty);
    }

    private static void WriteHook(string hookPath)
    {
        using var source = typeof(ClaudeCodeHookInstaller).Assembly.GetManifestResourceStream("hooks/" + HookFile)
            ?? throw new InvalidOperationException(HookFile);
        using var target = File.Create(hookPath);
        source.CopyTo(target);
    }

    private static bool NodeOnPath()
    {
        var name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, name)));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered the no-continue-question Stop hook in {Settings}")]
    private static partial void LogInstalled(ILogger logger, string settings);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not install the Stop hook under {ClaudeHome}")]
    private static partial void LogInstallFailed(ILogger logger, string claudeHome, Exception ex);
}
