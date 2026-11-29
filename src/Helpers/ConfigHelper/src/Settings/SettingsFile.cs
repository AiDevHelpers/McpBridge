using System.Text.Json;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>Values read from one settings file, plus problems found in it.</summary>
public sealed record SettingsLayer(IReadOnlyDictionary<string, bool> Values, IReadOnlyList<string> Problems);

/// <summary>Parses one settings file. Bad content is reported as a problem and ignored; it never throws.</summary>
public static class SettingsFile
{
    public static SettingsLayer Load(string path)
    {
        var values = new Dictionary<string, bool>(StringComparer.Ordinal);
        var problems = new List<string>();

        if (!File.Exists(path))
        {
            return new SettingsLayer(values, problems);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                problems.Add(Strings.Format("SettingsRootNotObject", path));
                values.Clear();
                return new SettingsLayer(values, problems);
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!SettingKeys.Defaults.ContainsKey(property.Name))
                {
                    problems.Add(Strings.Format("SettingsUnknownKey", path, property.Name));
                }
                else if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    values[property.Name] = property.Value.GetBoolean();
                }
                else
                {
                    problems.Add(Strings.Format("SettingsNotBoolean", path, property.Name));
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            problems.Add(Strings.Format("SettingsUnreadable", path, ex.GetType().Name));
            values.Clear();
        }

        return new SettingsLayer(values, problems);
    }
}

