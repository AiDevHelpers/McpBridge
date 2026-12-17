using System.Text.Json;

namespace AiDevHelpers.Host;

/// <summary>The process that asked for a policy write: its image path, the installed tray exe, and the session ids.</summary>
public sealed record PolicyCaller(string ImagePath, string InstalledTrayPath, uint SessionId, uint ConsoleSessionId);

/// <summary>The outcome of a write: Ok, a message for the tray, and the policy as stored (null when refused).</summary>
public sealed record PolicyWriteResult(bool Ok, string Message, IReadOnlyDictionary<string, string>? Stored);

/// <summary>
/// Writes policy.json for the LocalSystem Host. Only the installed tray, in the console session, may write. Changes are checked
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

    private static readonly string[] Modes = ["allow", "request", "deny"];

    public static PolicyWriteResult Write(string folder, string changes, PolicyCaller caller)
    {
        if (!IsTrayCaller(caller))
        {
            return Refused("refused: only the installed tray in the console session may change the policy.");
        }

        var wanted = new List<(string Category, string Mode)>();
        foreach (var pair in changes.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=');
            if (parts.Length != 2)
            {
                return Refused($"refused: '{pair}' is not category=mode.");
            }

            if (!Categories.Contains(parts[0], StringComparer.Ordinal))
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
            if (mode == "allow")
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
        caller.SessionId == caller.ConsoleSessionId
        && string.Equals(caller.ImagePath, caller.InstalledTrayPath, StringComparison.OrdinalIgnoreCase);

    private static PolicyWriteResult Refused(string message) => new(false, message, null);
}
