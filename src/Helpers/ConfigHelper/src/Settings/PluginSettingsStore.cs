using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiDevHelpers.Common;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>Why a plugin setting change was refused. The message never holds the value.</summary>
public sealed class PluginSettingException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>A stored value the host ignores (immutable).</summary>
public sealed record PluginSettingProblem(string PluginId, string Key, string Code, string Message);

/// <summary>
/// Reads and writes plugin sections, <c>plugins.&lt;id&gt;.&lt;key&gt;</c>. Global values are in a file only an administrator can
/// write; repo values are in the repo's settings file. Sections and keys it is not asked about are kept as they are.
/// </summary>
public sealed class PluginSettingsStore(string globalPath, string auditPath)
{
    public const string GlobalFileName = "settings.json";

    /// <summary>A repo file sets a key that only the global level may set.</summary>
    public const string NotAllowedInRepoCode = "PLG301";

    public string GlobalPath => globalPath;

    public static string RepoPathIn(string repository) => Path.Combine(repository, RepoSettingsFile.FolderName, "config.json");

    public static bool AllowsRepo(SettingDescriptor setting) => SettingRules.AllowsRepo(setting);

    /// <summary>The stored text (JSON for anything that is not a string) at one level, or null. A null repository is global.</summary>
    public string? Find(string pluginId, string key, string? repository)
    {
        var root = JsonObjectFile.TryReadObject(PathFor(repository));
        var section = (root?[SettingsFile.PluginsKey] as JsonObject)?[pluginId] as JsonObject;
        return section?[key] switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            var node => node.ToJsonString(),
        };
    }

    public void Set(string pluginId, SettingDescriptor setting, string value, string? repository, string actor)
    {
        if (setting.IsSecret)
        {
            throw new PluginSettingException(SettingValidator.InvalidValueCode, Strings.Format("PluginSettingSecret", setting.Key));
        }

        if (repository is null ? setting.Scope == SettingScopeMode.RepoOnly : !AllowsRepo(setting))
        {
            throw new PluginSettingException(NotAllowedInRepoCode, Strings.Format("PluginSettingScope", setting.Key));
        }

        if (!SettingValidator.IsValid(setting, value))
        {
            throw new PluginSettingException(SettingValidator.InvalidValueCode, Strings.Format("PluginSettingInvalid", setting.Key));
        }

        if (repository is not null && Find(pluginId, setting.Key, null) is var global
            && !SettingRules.MayOverride(setting, value, global is not null && SettingValidator.IsValid(setting, global) ? global : null))
        {
            throw new PluginSettingException(SettingValidator.InvalidValueCode, Strings.Format("PluginSettingLoosens", setting.Key));
        }

        var node = setting.Kind switch
        {
            SettingKind.Toggle => JsonValue.Create(bool.Parse(value)),
            SettingKind.Number => JsonValue.Create(double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture)),
            SettingKind.List or SettingKind.MultiSelect or SettingKind.Object => JsonNode.Parse(value),
            _ => JsonValue.Create(value),
        };
        SettingsWriter.Change(PathFor(repository), root => Section(Section(root, SettingsFile.PluginsKey), pluginId)[setting.Key] = node);
        Log("set", pluginId, setting.Key, repository, actor);
    }

    /// <summary>Removes the key at one level; false when it was not set.</summary>
    public bool Reset(string pluginId, SettingDescriptor setting, string? repository, string actor)
    {
        var path = PathFor(repository);
        if (Find(pluginId, setting.Key, repository) is null)
        {
            return false;
        }

        SettingsWriter.Change(path, root =>
        {
            var plugins = Section(root, SettingsFile.PluginsKey);
            var section = Section(plugins, pluginId);
            section.Remove(setting.Key);
            if (section.Count == 0)
            {
                plugins.Remove(pluginId);
            }

            if (plugins.Count == 0)
            {
                root.Remove(SettingsFile.PluginsKey);
            }
        });
        Log("reset", pluginId, setting.Key, repository, actor);
        return true;
    }

    /// <summary>The declared keys whose stored value is ignored, at the global level and in the given repo.</summary>
    public IReadOnlyList<PluginSettingProblem> Check(string pluginId, IEnumerable<SettingDescriptor> settings, string? repository)
    {
        var declared = settings.ToList();
        var problems = new List<PluginSettingProblem>();
        foreach (var setting in declared)
        {
            if (Find(pluginId, setting.Key, null) is { } value && !SettingValidator.IsValid(setting, value))
            {
                var resource = setting.IsSecret ? "PluginSettingPlainSecret" : "PluginSettingInvalid";
                problems.Add(new(pluginId, setting.Key, SettingValidator.InvalidValueCode, Strings.Format(resource, setting.Key)));
            }
        }

        foreach (var setting in repository is null ? [] : declared)
        {
            if (Find(pluginId, setting.Key, repository) is not { } value)
            {
                continue;
            }

            if (!AllowsRepo(setting))
            {
                problems.Add(new(pluginId, setting.Key, NotAllowedInRepoCode, Strings.Format("PluginSettingScope", setting.Key)));
            }
            else if (!SettingValidator.IsValid(setting, value))
            {
                problems.Add(new(pluginId, setting.Key, SettingValidator.InvalidValueCode, Strings.Format("PluginSettingInvalid", setting.Key)));
            }
        }

        return problems;
    }

    private static JsonObject Section(JsonObject parent, string name)
    {
        if (parent[name] is null)
        {
            var created = new JsonObject();
            parent[name] = created;
            return created;
        }

        // Something else is under that name; it is the person's, so the write stops.
        return parent[name] as JsonObject ?? throw new IOException(Strings.Format("PluginSettingShape", name));
    }

    private string PathFor(string? repository) => repository is null ? globalPath : RepoPathIn(repository);

    private void Log(string action, string pluginId, string key, string? repository, string actor)
    {
        var scope = repository is null ? "global" : "repo:" + repository;
        AuditLog.Append(auditPath, DateTime.UtcNow, $"{action} plugin={pluginId} key={key} scope={scope} actor={actor}");
    }
}
