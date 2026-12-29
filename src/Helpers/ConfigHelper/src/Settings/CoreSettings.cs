using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>
/// The built-in settings as descriptors, with their stored keys and defaults unchanged. Titles and descriptions are
/// resource names. The endpoint list and the model type map have their own screens and are not listed.
/// </summary>
public static class CoreSettings
{
    public static IReadOnlyList<SettingDescriptor> Descriptors { get; } =
    [
        .. SettingKeys.Defaults.Keys.Order(StringComparer.Ordinal).Select(Toggle),
        Value(SettingKeys.ModelsBackend, SettingKind.Dropdown, "ModelsBackend", SettingScopeMode.GlobalOnly, null, "simpleModelServer", "ollama"),
        Value(SettingKeys.OllamaStrategy, SettingKind.Dropdown, "OllamaStrategy", SettingScopeMode.GlobalAndRepo, "failover", "failover", "round-robin", "explicit"),
        Value(SettingKeys.CodeWorkDraftModelType, SettingKind.Text, "DraftModelType", SettingScopeMode.GlobalOnly, null),
        Value(SettingKeys.CodeWorkDifficultModelType, SettingKind.Text, "DifficultModelType", SettingScopeMode.GlobalOnly, null),
        Value(SettingKeys.PlanOrchestratorModelType, SettingKind.Text, "OrchestratorModelType", SettingScopeMode.GlobalOnly, "plan-orchestrator"),
        Number(SettingKeys.PlanMaxConcurrentUnits, "MaxConcurrentUnits", SettingScopeMode.GlobalOnly, "4", 1, 8),
        Number(SettingKeys.ReviewRecheckLimit, "ReviewRecheckLimit", SettingScopeMode.GlobalAndRepo, "4", 1, 10),
        Value(SettingKeys.ReviewPrompt, SettingKind.Text, "ReviewPrompt", SettingScopeMode.GlobalAndRepo, SettingsResolver.DefaultReviewPrompt),
        Value(SettingKeys.ReviewRequestTemplate, SettingKind.Text, "ReviewRequestTemplate", SettingScopeMode.GlobalOnly, SettingsResolver.DefaultPlanReviewRequest),
        Value(SettingKeys.ImplementationPrompt, SettingKind.Text, "ImplementationPrompt", SettingScopeMode.GlobalAndRepo, SettingsResolver.DefaultImplementationPrompt),
        Value(SettingKeys.ImplementationReviewPrompt, SettingKind.Text, "ImplementationReviewPrompt", SettingScopeMode.GlobalAndRepo, SettingsResolver.DefaultImplementationReviewPrompt),
        Value(SettingKeys.WorktreeRoot, SettingKind.Path, "WorktreeRoot", SettingScopeMode.GlobalOnly, null),
    ];

    /// <summary>The built-in settings over the two config files.</summary>
    public static LayeredSettings Open(string globalPath, string? repository)
    {
        string PathFor(string? level) => level is null ? globalPath : SettingsLocations.Repo(level);

        return new LayeredSettings(
            Descriptors,
            repository,
            (key, level) => Find(PathFor(level), key),
            (setting, value, level) =>
            {
                if (setting.Key == SettingKeys.ReviewRequestTemplate && !SettingsResolver.IsValidRequestTemplate(value))
                {
                    throw new PluginSettingException(SettingValidator.InvalidValueCode, Strings.Format("PluginSettingInvalid", setting.Key));
                }

                if (setting.Kind == SettingKind.Toggle)
                {
                    SettingsWriter.Set(PathFor(level), setting.Key, bool.Parse(value));
                }
                else
                {
                    SettingsWriter.Change(PathFor(level), root => root[setting.Key] = value);
                }
            },
            (setting, level) => SettingsWriter.Clear(PathFor(level), setting.Key));
    }

    // A blank text and a template without its placeholders are skipped, as the readers of these keys skip them.
    private static string? Find(string path, string key)
    {
        if (SettingKeys.Defaults.ContainsKey(key))
        {
            return SettingsFile.Load(path).Values.TryGetValue(key, out var on) ? (on ? "true" : "false") : null;
        }

        var text = SettingsFile.LoadText(path, key);
        return string.IsNullOrWhiteSpace(text) || (key == SettingKeys.ReviewRequestTemplate && !SettingsResolver.IsValidRequestTemplate(text))
            ? null
            : text;
    }

    private static SettingDescriptor Toggle(string key)
    {
        var name = string.Concat(key[(key.IndexOf('.', StringComparison.Ordinal) + 1)..].Select((c, i) => i == 0 ? char.ToUpperInvariant(c) : c));
        name = key switch
        {
            SettingKeys.SkillAdaptiveContext or SettingKeys.SkillProcessTools or SettingKeys.SkillWslTools => "Skill" + name,
            SettingKeys.CodeWorkEnabled => "CodeWorkEnabled",
            _ => name,
        };
        return new SettingDescriptor(key, SettingKind.Toggle, "SettingLabel" + name, "SettingDescription" + name)
        {
            Default = SettingKeys.Defaults[key] ? "true" : "false",
            Scope = SettingKeys.GlobalOnlyToggles.Contains(key) ? SettingScopeMode.GlobalOnly : SettingScopeMode.GlobalAndRepo,
            // Skills decide which tools are registered, which happens once.
            Reloadable = !key.StartsWith("skills.", StringComparison.Ordinal),
        };
    }

    private static SettingDescriptor Value(
        string key, SettingKind kind, string name, SettingScopeMode scope, string? fallback, params string[] choices) =>
        new(key, kind, "SettingLabel" + name, "SettingDescription" + name)
        {
            Default = fallback,
            Scope = scope,
            Choices = [.. choices.Select(c => new SettingChoice(c, c))],
        };

    private static SettingDescriptor Number(string key, string name, SettingScopeMode scope, string fallback, double min, double max) =>
        new(key, SettingKind.Number, "SettingLabel" + name, "SettingDescription" + name)
        {
            Default = fallback,
            Scope = scope,
            Min = min,
            Max = max,
        };
}
