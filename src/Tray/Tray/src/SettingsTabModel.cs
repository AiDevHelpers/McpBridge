using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Tray;

/// <summary>One row of the Settings tab: the key, whether the edited file holds its own value, and the value in effect.</summary>
public sealed record SettingRow(string Key, OverrideState State, string Value);

/// <summary>
/// The Settings tab's logic, free of WPF so it can be tested. Edits the global file when no repo root is given,
/// otherwise the repo's <c>.aidevhelpers\config.json</c>. Only the tray writes these files.
/// </summary>
public sealed class SettingsTabModel(string globalPath, string? repoRoot)
{
    private readonly LayeredSettings _settings = CoreSettings.Open(globalPath, repoRoot);

    /// <summary>The repo being edited, or null when the global file is being edited.</summary>
    public string? RepoRoot => repoRoot;

    /// <summary>The file the Apply calls write.</summary>
    public string TargetPath => repoRoot is null ? globalPath : SettingsLocations.Repo(repoRoot);

    /// <summary>The toggles of the target file. Global-only ones (codeWork.*) are not listed.</summary>
    public IReadOnlyList<SettingRow> Rows() =>
        [.. _settings.Rows()
            .Where(r => r.Descriptor.Kind == SettingKind.Toggle && !SettingKeys.GlobalOnlyToggles.Contains(r.Descriptor.Key))
            .OrderBy(r => r.Descriptor.Key, StringComparer.Ordinal)
            .Select(r => new SettingRow(r.Descriptor.Key, r.State, r.Value!))];

    /// <summary>True after a skills.* toggle changed: those gate tool registration at startup, so the server must restart.</summary>
    public bool RestartPending { get; private set; }

    /// <summary>Writes the value to the target file. Null removes the key so the layer below applies.</summary>
    public void Apply(string key, string? value)
    {
        if (value is null)
        {
            _settings.Reset(key);
        }
        else
        {
            _settings.Set(key, value);
        }

        RestartPending |= !CoreSettings.Descriptors.First(d => d.Key == key).Reloadable;
    }
    /// <summary>The resource name of the label for a key.</summary>
    public static string LabelResource(string key) => key switch
    {
        SettingKeys.ContextClean => "SettingLabelContextClean",
        SettingKeys.DraftGuidance => "SettingLabelDraftGuidance",
        SettingKeys.DebuggerTelemetry => "SettingLabelDebuggerTelemetry",
        SettingKeys.InstructionStore => "SettingLabelInstructionStore",
        SettingKeys.SkillAdaptiveContext => "SettingLabelSkillAdaptiveContext",
        SettingKeys.SkillProcessTools => "SettingLabelSkillProcessTools",
        SettingKeys.SkillWslTools => "SettingLabelSkillWslTools",
        SettingKeys.CodeWorkEnabled => "SettingLabelCodeWorkEnabled",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "No label for this setting."),
    };
}

