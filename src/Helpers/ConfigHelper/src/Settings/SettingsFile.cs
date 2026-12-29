using System.Text.Json;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>Values read from one settings file, plus problems found in it.</summary>
public sealed record SettingsLayer(IReadOnlyDictionary<string, bool> Values, IReadOnlyList<string> Problems);

/// <summary>One Ollama endpoint from the ollama.endpoints list.</summary>
public sealed record OllamaEndpointSetting(string Name, string Url, bool Primary, IReadOnlyList<string> Models);

/// <summary>The endpoint list from one file (null when the file has no such key) and the problems found in it.</summary>
public sealed record EndpointsLayer(IReadOnlyList<OllamaEndpointSetting>? Endpoints, IReadOnlyList<string> Problems);

/// <summary>One model type from modelServer.modelTypes: Target is "router" or "chat", Model the model name.</summary>
public sealed record ModelTypeSettingValue(string Target, string Model);

/// <summary>Parses one settings file. Bad content is reported as a problem and ignored; it never throws.</summary>
public static class SettingsFile
{
    /// <summary>The key that holds every plugin's section, by plugin id.</summary>
    public const string PluginsKey = "plugins";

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
                if (SettingKeys.ValueKeys.Contains(property.Name) || property.Name == PluginsKey)
                {
                    // Read by LoadEndpoints or LoadText, or by the plugin settings store.
                }
                else if (!SettingKeys.Defaults.ContainsKey(property.Name))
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

    /// <summary>Reads the ollama.endpoints list from one file. Null Endpoints means the key is absent in that file.</summary>
    public static EndpointsLayer LoadEndpoints(string path)
    {
        var problems = new List<string>();
        if (!File.Exists(path))
        {
            return new EndpointsLayer(null, problems);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty(SettingKeys.OllamaEndpoints, out var list))
            {
                return new EndpointsLayer(null, problems);
            }

            if (list.ValueKind != JsonValueKind.Array)
            {
                problems.Add(Strings.Format("SettingsEndpointsNotArray", path));
                return new EndpointsLayer(null, problems);
            }

            var endpoints = new List<OllamaEndpointSetting>();
            foreach (var item in list.EnumerateArray())
            {
                if (TryParseEndpoint(item, out var endpoint))
                {
                    endpoints.Add(endpoint);
                }
                else
                {
                    problems.Add(Strings.Format("SettingsEndpointInvalid", path));
                }
            }

            return new EndpointsLayer(endpoints, problems);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            problems.Add(Strings.Format("SettingsUnreadable", path, ex.GetType().Name));
            return new EndpointsLayer(null, problems);
        }
    }

    /// <summary>Reads the ollama.strategy text from one file. Null when the key is absent or not a string.</summary>
    public static string? LoadStrategy(string path) => LoadText(path, SettingKeys.OllamaStrategy);

    /// <summary>Reads one text value from a file. Null when the file or key is absent, or the value is not a string.</summary>
    public static string? LoadText(string path, string key)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(key, out var value)
                && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads modelServer.modelTypes from one file. Empty when the file or key is absent, or an entry is malformed (that entry is skipped).</summary>
    public static IReadOnlyDictionary<string, ModelTypeSettingValue> LoadModelTypes(string path)
    {
        var result = new Dictionary<string, ModelTypeSettingValue>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty(SettingKeys.ModelServerModelTypes, out var types)
                || types.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var entry in types.EnumerateObject())
            {
                if (entry.Value.ValueKind == JsonValueKind.Object
                    && entry.Value.TryGetProperty("target", out var target) && target.ValueKind == JsonValueKind.String
                    && entry.Value.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String)
                {
                    result[entry.Name] = new ModelTypeSettingValue(target.GetString()!, model.GetString()!);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Unreadable file: no model types, reported by the callers as unconfigured.
        }

        return result;
    }

    private static bool TryParseEndpoint(JsonElement item, out OllamaEndpointSetting endpoint)
    {
        endpoint = null!;
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString())
            || !item.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(url.GetString()))
        {
            return false;
        }

        var primary = item.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True;
        var models = new List<string>();
        if (item.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array)
        {
            models.AddRange(m.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));
        }

        endpoint = new OllamaEndpointSetting(name.GetString()!, url.GetString()!, primary, models);
        return true;
    }
}

