using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiDevHelpers.Tray;

/// <summary>One model profile from the SimpleModelServer GET /admin/config response.</summary>
public sealed record SmsProfile(int Id, string Nickname, bool IsDefault, string MainModel);

/// <summary>
/// The global settings the Models tab edits, as the SimpleModelServer admin API reports them. Every value is text,
/// because the admin POST takes text and the server parses it (for example "auto" for GPU layers).
/// </summary>
public sealed record SmsGlobalSettings(
    string RouterHost,
    string RouterPort,
    string RouterModelName,
    string MainModel,
    string DraftModel,
    string EmbedModel,
    string ConfigurationId,
    string ContextSize,
    string GpuLayers,
    string CpuThreads,
    string DraftMode,
    string DefaultAgentType,
    IReadOnlyList<SmsProfile> Profiles);

/// <summary>The result of one POST /admin/config call.</summary>
public sealed record SmsUpdateResult(bool Ok, bool RequiresRestart, string Message);

/// <summary>
/// Reads and writes the SimpleModelServer admin config. Pure: no HTTP and no WPF, so it can be tested. The setting
/// names are the server's camelCase names (see GlobalSettingRegistry in the SimpleModelServer repo).
/// </summary>
public static class SmsAdminParser
{
    /// <summary>The server's DraftMode values (SimpleModelServer.Config DraftMode enum), in its declaration order.</summary>
    public static IReadOnlyList<string> DraftModes { get; } = ["Preview", "Cleanup", "Both", "None", "Verify"];

    /// <summary>The number a setting's text holds, for a NumberBox's Value. Null when the text is blank or not a number.</summary>
    public static double? NumberFor(string text) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : null;

    private static readonly HashSet<string> RestartSettings = new(StringComparer.Ordinal)
    {
        "routerPort", "routerHost", "draftModel", "mainModel", "configurationId",
    };

    /// <summary>The global settings the tab shows, in display order.</summary>
    public static IReadOnlyList<string> EditableSettings { get; } =
    [
        "routerHost", "routerPort", "routerModelName", "mainModel", "draftModel", "embedModel",
        "configurationId", "contextSize", "gpuLayers", "cpuThreads", "draftMode", "defaultAgentType",
    ];

    /// <summary>Reads the global section and the profile list. Null when the text is not a config response.</summary>
    public static SmsGlobalSettings? ParseConfig(string json)
    {
        try
        {
            JsonNode? root = JsonNode.Parse(json);
            JsonObject? global = root?["global"] as JsonObject;
            if (global is null)
            {
                return null;
            }

            List<SmsProfile> profiles = [];
            if (root?["profiles"] is JsonArray array)
            {
                foreach (JsonNode? node in array)
                {
                    if (node is JsonObject profile)
                    {
                        profiles.Add(new SmsProfile(
                            Id: profile["id"]?.GetValue<int>() ?? 0,
                            Nickname: Text(profile["nickname"]),
                            IsDefault: profile["isDefault"]?.GetValue<bool>() ?? false,
                            MainModel: Text(profile["mainModel"])));
                    }
                }
            }

            return new SmsGlobalSettings(
                RouterHost: Text(global["routerHost"]),
                RouterPort: Text(global["routerPort"]),
                RouterModelName: Text(global["routerModelName"]),
                MainModel: Text(global["mainModel"]),
                DraftModel: Text(global["draftModel"]),
                EmbedModel: Text(global["embedModel"]),
                ConfigurationId: Text(global["configurationId"]),
                ContextSize: Text(global["contextSize"]),
                GpuLayers: Text(global["gpuLayers"]),
                CpuThreads: Text(global["cpuThreads"]),
                DraftMode: Text(global["draftMode"]),
                DefaultAgentType: Text(global["defaultAgentType"]),
                Profiles: profiles);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The settings whose text differs between the loaded values and the edited ones, in display order.</summary>
    public static IReadOnlyList<(string Setting, string Value)> Changed(SmsGlobalSettings before, SmsGlobalSettings after)
    {
        var changes = new List<(string Setting, string Value)>();
        foreach (string setting in EditableSettings)
        {
            string old = Value(before, setting);
            string now = Value(after, setting);
            if (!string.Equals(old, now, StringComparison.Ordinal))
            {
                changes.Add((setting, now));
            }
        }

        return changes;
    }

    /// <summary>The POST /admin/config body: { "setting": ..., "value": ... }.</summary>
    public static string SettingBody(string setting, string value)
    {
        var body = new JsonObject { ["setting"] = setting, ["value"] = value };
        return body.ToJsonString();
    }

    /// <summary>True when the server applies the setting only after a restart.</summary>
    public static bool RequiresRestart(string setting) => RestartSettings.Contains(setting);

    /// <summary>Reads the POST /admin/config answer: success and restart flag, or the error text.</summary>
    public static SmsUpdateResult ParseUpdate(string json)
    {
        try
        {
            JsonObject? obj = JsonNode.Parse(json) as JsonObject;
            if (obj is null)
            {
                return new SmsUpdateResult(false, false, json);
            }

            bool ok = obj["success"]?.GetValue<bool>() ?? false;
            bool restart = obj["requiresRestart"]?.GetValue<bool>() ?? false;
            string message = ok ? Text(obj["message"]) : Text(obj["error"]);
            return new SmsUpdateResult(ok, restart, message);
        }
        catch (JsonException)
        {
            return new SmsUpdateResult(false, false, json);
        }
    }

    /// <summary>The text of one editable setting.</summary>
    public static string ValueOf(SmsGlobalSettings settings, string setting) => Value(settings, setting);

    /// <summary>The agent type names from the config's agents section, in order. Empty when the text has none.</summary>
    public static IReadOnlyList<string> AgentNames(string json)
    {
        try
        {
            return JsonNode.Parse(json)?["agents"] is JsonObject agents ? agents.Select(a => a.Key).ToList() : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Value(SmsGlobalSettings settings, string setting) => setting switch
    {
        "routerHost" => settings.RouterHost,
        "routerPort" => settings.RouterPort,
        "routerModelName" => settings.RouterModelName,
        "mainModel" => settings.MainModel,
        "draftModel" => settings.DraftModel,
        "embedModel" => settings.EmbedModel,
        "configurationId" => settings.ConfigurationId,
        "contextSize" => settings.ContextSize,
        "gpuLayers" => settings.GpuLayers,
        "cpuThreads" => settings.CpuThreads,
        "draftMode" => settings.DraftMode,
        "defaultAgentType" => settings.DefaultAgentType,
        _ => throw new ArgumentException("Unknown setting.", nameof(setting)),
    };

    private static string Text(JsonNode? node) => node?.ToString() ?? string.Empty;
}

/// <summary>Talks to the SimpleModelServer admin endpoints on the router. Localhost is trusted, so no key is sent.</summary>
public sealed class SmsAdminClient(HttpClient http)
{
    /// <summary>GET /admin/config. Null when the router cannot be reached or does not answer 200.</summary>
    public async Task<string?> GetConfigAsync(Uri router, CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(new Uri(router, "/admin/config"), ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>POST /admin/config for one setting. Returns the server's answer; an unreachable router is a failed result.</summary>
    public async Task<SmsUpdateResult> PostSettingAsync(Uri router, string setting, string value, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(SmsAdminParser.SettingBody(setting, value), Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await http.PostAsync(new Uri(router, "/admin/config"), content, ct).ConfigureAwait(false);
            return SmsAdminParser.ParseUpdate(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new SmsUpdateResult(false, false, ex.Message);
        }
    }

    /// <summary>POST /admin/reload. True when the router accepted it.</summary>
    public async Task<bool> ReloadAsync(Uri router, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent("{}", Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await http.PostAsync(new Uri(router, "/admin/reload"), content, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }
}
