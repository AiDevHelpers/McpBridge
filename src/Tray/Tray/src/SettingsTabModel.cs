using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>How one toggle is set in the file being edited: inherit from the layer below, or forced on or off.</summary>
public enum ToggleState
{
    Inherit,
    On,
    Off,
}

/// <summary>One row of the Settings tab: the key, its state in the edited file, and its effective value.</summary>
public sealed record SettingRow(string Key, ToggleState State, bool EffectiveValue);

/// <summary>
/// The Settings tab's logic, free of WPF so it can be tested. Edits the global file when no repo root is given,
/// otherwise the repo's <c>.aidevhelpers\config.json</c>. Only the tray writes these files.
/// </summary>
public sealed class SettingsTabModel
{
    private readonly string _globalPath;

    public SettingsTabModel(string globalPath, string? repoRoot)
    {
        _globalPath = globalPath;
        RepoRoot = repoRoot;
        TargetPath = repoRoot is null ? globalPath : SettingsLocations.Repo(repoRoot);
    }

    /// <summary>The repo being edited, or null when the global file is being edited.</summary>
    public string? RepoRoot { get; }

    /// <summary>The file the Apply calls write.</summary>
    public string TargetPath { get; }

    /// <summary>The state of each key in the target file, plus its effective value after every layer.</summary>
    public IReadOnlyList<SettingRow> Rows()
    {
        var local = SettingsFile.Load(TargetPath).Values;
        var effective = new SettingsResolver(_globalPath, RepoRoot is null ? null : TargetPath).Current().Values;

        // Global-only keys (codeWork.*) are not per-repo toggles, so this tab does not list them.
        return SettingKeys.Defaults.Keys
            .Where(key => !SettingKeys.GlobalOnlyToggles.Contains(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .Select(key => new SettingRow(
                key,
                local.TryGetValue(key, out var value) ? (value ? ToggleState.On : ToggleState.Off) : ToggleState.Inherit,
                effective[key]))
            .ToList();
    }

    /// <summary>True after a skills.* toggle changed: those gate tool registration at startup, so the server must restart.</summary>
    public bool RestartPending { get; private set; }

    /// <summary>Writes the state to the target file. Inherit removes the key so the layer below applies.</summary>
    public void Apply(string key, ToggleState state)
    {
        if (key.StartsWith("skills.", StringComparison.Ordinal))
        {
            RestartPending = true;
        }

        switch (state)
        {
            case ToggleState.On:
                SettingsWriter.Set(TargetPath, key, true);
                break;
            case ToggleState.Off:
                SettingsWriter.Set(TargetPath, key, false);
                break;
            default:
                SettingsWriter.Clear(TargetPath, key);
                break;
        }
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

