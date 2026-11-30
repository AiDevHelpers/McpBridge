using System.Text.Json;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>
/// Writes one toggle in a settings file. Only the tray calls this; MCP clients never write settings.
/// Writes go to a temp file first and then replace the target, so a crash never leaves a half-written file.
/// </summary>
public static class SettingsWriter
{
    /// <summary>Sets a key to true or false. Rewrites the file, keeping the other valid keys.</summary>
    public static void Set(string path, string key, bool value)
    {
        RequireKnown(key);
        var values = Existing(path);
        values[key] = value;
        Save(path, values);
    }

    /// <summary>Removes a key, so the file no longer overrides it and the layer below applies.</summary>
    public static void Clear(string path, string key)
    {
        RequireKnown(key);
        var values = Existing(path);
        values.Remove(key);
        Save(path, values);
    }

    private static void RequireKnown(string key)
    {
        if (!SettingKeys.Defaults.ContainsKey(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }
    }

    // A file that cannot be read is replaced; its valid entries are kept where SettingsFile can read them.
    private static Dictionary<string, bool> Existing(string path) =>
        new(SettingsFile.Load(path).Values, StringComparer.Ordinal);

    private static void Save(string path, IReadOnlyDictionary<string, bool> values)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        var ordered = values.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var json = JsonSerializer.Serialize(ordered, new JsonSerializerOptions { WriteIndented = true }) + "\n";

        var temp = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}

