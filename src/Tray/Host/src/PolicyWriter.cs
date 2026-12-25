using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiDevHelpers.Host;

/// <summary>The process that asked for a policy write: its image path, the installed tray exe, and whether its session is an active logon.</summary>
public sealed record PolicyCaller(string ImagePath, string InstalledTrayPath, bool SessionIsActive);

/// <summary>The outcome of a write: Ok, a message for the tray, and the policy as stored (null when refused).</summary>
public sealed record PolicyWriteResult(bool Ok, string Message, IReadOnlyDictionary<string, string>? Stored);

/// <summary>
/// Writes policy.json for the LocalSystem Host. Only the installed tray, in an active logon session, may write. Changes are checked
/// before anything is written: one bad pair refuses the whole change and leaves the file as it was.
/// </summary>
public static class PolicyWriter
{
    // Must match ToolCatalog.Categories in AiDevHelpers.MCP.Core (server-control is not changeable). Unit 4 adds a test that compares them.
    private static readonly string[] Categories =
    [
        "ide-read", "ide-edit", "ide-debug", "code-index", "semantic-index", "planning", "token-economy", "code-work", "files", "git",
        "build-test", "process-exec", "containers-wsl", "install-setup", "config", "models", "diagnostics", "localization-lint", "timers", "other",
    ];

    // A plugin id is dotted. A plugin with no entry is denied, so its "allow" is stored rather than removed.
    private static readonly Regex PluginId = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant);

    private static readonly string[] Modes = ["allow", "request", "deny"];

    private static readonly object Gate = new();

    public static PolicyWriteResult Write(string folder, string changes, PolicyCaller caller)
    {
        if (!IsTrayCaller(caller))
        {
            return Refused("refused: only the installed tray in an active logon session may change the policy.");
        }

        var wanted = new List<(string Category, string Mode)>();
        foreach (var pair in changes.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=');
            if (parts.Length != 2)
            {
                return Refused($"refused: '{pair}' is not category=mode.");
            }

            if (!Categories.Contains(parts[0], StringComparer.Ordinal) && !PluginId.IsMatch(parts[0]))
            {
                return Refused($"refused: unknown category '{parts[0]}'.");
            }

            if (!Modes.Contains(parts[1], StringComparer.Ordinal))
            {
                return Refused($"refused: unknown mode '{parts[1]}'.");
            }

            wanted.Add((parts[0], parts[1]));
        }

        if (wanted.Count == 0)
        {
            return Refused("refused: no changes given.");
        }

        // One writer at a time: the read, merge and replace below must not interleave with another write, or a change is lost.
        lock (Gate)
        {
            return Apply(folder, wanted);
        }
    }

    private static PolicyWriteResult Apply(string folder, List<(string Category, string Mode)> wanted)
    {
        var path = Path.Combine(folder, "policy.json");
        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(path))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("categories", out var existing) && existing.ValueKind == JsonValueKind.Object)
                {
                    foreach (var entry in existing.EnumerateObject())
                    {
                        current[entry.Name] = entry.Value.GetString() ?? "allow";
                    }
                }
            }
            catch (JsonException)
            {
                return Refused("refused: the current policy file cannot be read; it was left as it was.");
            }
        }

        foreach (var (category, mode) in wanted)
        {
            if (mode == "allow" && !PluginId.IsMatch(category))
            {
                current.Remove(category);
            }
            else
            {
                current[category] = mode;
            }
        }

        Directory.CreateDirectory(folder);
        var json = JsonSerializer.Serialize(new { categories = current });
        var temp = Path.Combine(folder, "policy." + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);

        return new PolicyWriteResult(true, $"policy set: {wanted.Count} change(s)", current);
    }

    private static bool IsTrayCaller(PolicyCaller caller) =>
        caller.SessionIsActive
        && string.Equals(caller.ImagePath, caller.InstalledTrayPath, StringComparison.OrdinalIgnoreCase);

    private static PolicyWriteResult Refused(string message) => new(false, message, null);
}
