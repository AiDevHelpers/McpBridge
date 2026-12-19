using System.Globalization;
using System.Text.Json;

namespace AiDevHelpers.Tray.Contracts;

/// <summary>
/// A component's reported version. SimpleModelServer and the VS and VS Code extensions write their record when they start; the
/// tray reads the records to show versions on the Services and Updates pages.
/// </summary>
public sealed record ComponentVersion(string Component, string Version, DateTime ReportedUtc);

/// <summary>Reads and writes the component version records: one JSON file per component under the versions folder.</summary>
public static class ComponentVersionStore
{
    /// <summary>The folder the records live in, under the machine's ProgramData.</summary>
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "versions");

    /// <summary>Writes the component's record. The file is replaced in one step, so a reader never sees half of it.</summary>
    public static void Write(string folder, string component, string version, DateTime reportedUtc)
    {
        var key = KeyFor(component);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, key + ".json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new ComponentVersion(component, version, reportedUtc)));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Every readable record in the folder. A file that does not parse is skipped, not thrown.</summary>
    public static IReadOnlyList<ComponentVersion> ReadAll(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var records = new List<ComponentVersion>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                var record = JsonSerializer.Deserialize<ComponentVersion>(File.ReadAllText(file));
                if (record is not null && !string.IsNullOrWhiteSpace(record.Component) && !string.IsNullOrWhiteSpace(record.Version))
                {
                    records.Add(record);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // A record that cannot be read is left out of the list.
            }
        }

        return records.OrderBy(r => r.Component, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The file key for a component name: lower-case letters and digits only, so the name cannot escape the folder.</summary>
    public static string KeyFor(string component)
    {
        var key = new string(component.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return key.Length == 0 ? throw new ArgumentException("A component name needs a letter or a digit.", nameof(component)) : key;
    }
}

/// <summary>
/// The tray's policy write: one line, "setpolicy categories" with the changes as category=mode pairs joined by ';' (no spaces). The
/// service answers "ok" or "refused message". The Host checks the caller (see PolicyWriter) and writes the file.
/// </summary>
public static class TrayPolicyWire
{
    public const string Verb = "setpolicy";

    public static string Format(string changes) => $"{Verb} {changes}";

    /// <summary>True when the line is a policy write; changes receives the pairs.</summary>
    public static bool TryParse(string line, out string changes)
    {
        var text = line.Trim();
        if (text.StartsWith(Verb + " ", StringComparison.Ordinal) && text.IndexOf(' ') == Verb.Length)
        {
            changes = text[(Verb.Length + 1)..];
            return changes.Length > 0 && !changes.Contains(' ');
        }

        changes = string.Empty;
        return false;
    }
}

/// <summary>The pipe line that saves the machine-wide Visual Studio edition: <c>setedition Insiders</c>. The Host writes it to ProgramData.</summary>
public static class TrayEditionWire
{
    public const string Verb = "setedition";

    public static string Format(string edition) => $"{Verb} {edition}";

    /// <summary>True when the line is an edition write; edition receives the value (one word).</summary>
    public static bool TryParse(string line, out string edition)
    {
        var text = line.Trim();
        if (text.StartsWith(Verb + " ", StringComparison.Ordinal))
        {
            edition = text[(Verb.Length + 1)..];
            return edition.Length > 0 && !edition.Contains(' ');
        }

        edition = string.Empty;
        return false;
    }
}

public enum TrayVerb
{
    Quit,
    Started,
}

/// <summary>One message from the tray to the service: the verb, the user's SID, and the logon session id.</summary>
public sealed record TrayMessage(TrayVerb Verb, string Sid, int SessionId)
{
    /// <summary>The pipe name the Host listens on.</summary>
    public const string PipeName = "AiDevHelpers.Tray";

    /// <summary>One line: "verb sid sessionId".</summary>
    public static string Format(TrayVerb verb, string sid, int sessionId) =>
        $"{Word(verb)} {sid} {sessionId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The message, or null when the line is not a known verb with a SID and a session id.</summary>
    public static TrayMessage? Parse(string line)
    {
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !TryVerb(parts[0], out var verb) || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var session))
        {
            return null;
        }

        return new TrayMessage(verb, parts[1], session);
    }

    private static string Word(TrayVerb verb) => verb switch
    {
        TrayVerb.Quit => "quit",
        TrayVerb.Started => "started",
        _ => throw new ArgumentOutOfRangeException(nameof(verb)),
    };

    private static bool TryVerb(string word, out TrayVerb verb)
    {
        switch (word)
        {
            case "quit": verb = TrayVerb.Quit; return true;
            case "started": verb = TrayVerb.Started; return true;
            default: verb = default; return false;
        }
    }
}
