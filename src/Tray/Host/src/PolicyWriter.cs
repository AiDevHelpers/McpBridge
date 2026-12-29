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

    // A plugin id is dotted, and its own rows are "id/item". A missing entry means deny or the row's default, so "allow" is stored.
    private static readonly Regex PluginId = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+(/[^/=;\s]+)?$", RegexOptions.CultureInvariant);

    private static readonly string[] Modes = ["allow", "request", "deny"];

    public static PolicyWriteResult Write(string folder, string changes, PolicyCaller caller)
    {
        if (!IsTrayCaller(caller))
        {
            return Refused("refused: only the installed tray in an active logon session may change the policy.");
        }

        var wanted = new List<(string Category, string? Mode)>();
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

        return Locked(folder, () => Apply(folder, wanted));
    }

    /// <summary>The plugins CLI's write, for an elevated administrator: one plugin's mode, or null to drop its entry.</summary>
    public static PolicyWriteResult SetPlugin(string folder, string id, string? mode)
    {
        if (!PluginId.IsMatch(id))
        {
            return Refused($"refused: '{id}' is not a plugin id.");
        }

        if (mode is not null && !Modes.Contains(mode, StringComparer.Ordinal))
        {
            return Refused($"refused: unknown mode '{mode}'.");
        }

        return Locked(folder, () => Apply(folder, [(id, mode)]));
    }

    /// <summary>The stored entries; empty when there is no readable policy file.</summary>
    public static IReadOnlyDictionary<string, string> Read(string folder)
    {
        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var path = Path.Combine(folder, "policy.json");
            if (File.Exists(path))
            {
                ReadInto(path, current);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            current.Clear();
        }

        return current;
    }

    // One writer at a time, across processes: the service and the CLI must not interleave a read, merge and replace.
    private static PolicyWriteResult Locked(string folder, Func<PolicyWriteResult> write)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "policy.lock");
        for (var attempt = 0; ; attempt++)
        {
            FileStream held;
            try
            {
                held = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (attempt < 500 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(10);
                continue;
            }

            using (held)
            {
                return write();
            }
        }
    }

    private static void ReadInto(string path, Dictionary<string, string> current)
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

    private static PolicyWriteResult Apply(string folder, List<(string Category, string? Mode)> wanted)
    {
        var path = Path.Combine(folder, "policy.json");
        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(path))
        {
            try
            {
                ReadInto(path, current);
            }
            catch (JsonException)
            {
                return Refused("refused: the current policy file cannot be read; it was left as it was.");
            }
        }

        foreach (var (category, mode) in wanted)
        {
            if (mode is null || (mode == "allow" && !PluginId.IsMatch(category)))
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
        Replace(temp, path);

        return new PolicyWriteResult(true, $"policy set: {wanted.Count} change(s)", current);
    }

    // A scanner or a reader can hold policy.json for a moment, and Windows refuses to replace an open file.
    private static void Replace(string temp, string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < 500 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(10);
            }
        }
    }

    private static bool IsTrayCaller(PolicyCaller caller) =>
        caller.SessionIsActive
        && string.Equals(caller.ImagePath, caller.InstalledTrayPath, StringComparison.OrdinalIgnoreCase);

    private static PolicyWriteResult Refused(string message) => new(false, message, null);
}
