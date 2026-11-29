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
                problems.Add($"{path}: root must be a JSON object; file ignored");
                values.Clear();
                return new SettingsLayer(values, problems);
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!SettingKeys.Defaults.ContainsKey(property.Name))
                {
                    problems.Add($"{path}: unknown key '{property.Name}' ignored");
                }
                else if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    values[property.Name] = property.Value.GetBoolean();
                }
                else
                {
                    problems.Add($"{path}: '{property.Name}' must be true or false; ignored");
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            problems.Add($"{path}: could not read settings ({ex.GetType().Name}); file ignored");
            values.Clear();
        }

        return new SettingsLayer(values, problems);
    }
}

