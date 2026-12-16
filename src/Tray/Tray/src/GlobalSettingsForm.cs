using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>The values the Config page's global settings form shows and saves.</summary>
public sealed record GlobalSettingsDraft(
    IDictionary<string, bool> Toggles,
    string Backend,
    string Strategy,
    string DraftModelType,
    string DifficultModelType,
    string ReviewPrompt);

/// <summary>
/// The global settings form on the Config page: every toggle, the model backend and endpoint strategy, and the two code_work model
/// types. Secret and list-valued keys (ollama.endpoints, modelServer.modelTypes) are not on the form. Only the tray writes the file,
/// and it keeps every other key in it.
/// </summary>
public sealed class GlobalSettingsForm
{
    /// <summary>Every global key the form shows: the toggles, the backend and strategy, and the two code_work model types.</summary>
    public static IReadOnlyList<string> FormKeys { get; } =
    [
        .. SettingKeys.Defaults.Keys,
        SettingKeys.ModelsBackend,
        SettingKeys.OllamaStrategy,
        SettingKeys.CodeWorkDraftModelType,
        SettingKeys.CodeWorkDifficultModelType,
        SettingKeys.ReviewPrompt,
    ];

    /// <summary>Global keys the form leaves out: lists and objects that the Settings and Models tabs edit, and text values edited elsewhere (worktree root).</summary>
    public static IReadOnlyList<string> NotOnForm { get; } = [SettingKeys.OllamaEndpoints, SettingKeys.ModelServerModelTypes, SettingKeys.WorktreeRoot];

    private readonly string _path;

    public GlobalSettingsForm(string path) => _path = path;

    public GlobalSettingsDraft Load()
    {
        var file = SettingsFile.Load(_path).Values;
        var toggles = SettingKeys.Defaults.ToDictionary(
            pair => pair.Key,
            pair => file.TryGetValue(pair.Key, out var value) ? value : pair.Value,
            StringComparer.Ordinal);

        return new GlobalSettingsDraft(
            toggles,
            SettingsFile.LoadText(_path, SettingKeys.ModelsBackend) ?? ModelBackends.SimpleModelServer,
            SettingsFile.LoadText(_path, SettingKeys.OllamaStrategy) ?? ModelStrategies.Failover,
            SettingsFile.LoadText(_path, SettingKeys.CodeWorkDraftModelType) ?? string.Empty,
            SettingsFile.LoadText(_path, SettingKeys.CodeWorkDifficultModelType) ?? string.Empty,
            SettingsFile.LoadText(_path, SettingKeys.ReviewPrompt) ?? string.Empty);
    }

    /// <summary>Writes the draft. Refuses a backend or strategy outside its list before it writes anything.</summary>
    public void Save(GlobalSettingsDraft draft)
    {
        if (!ModelBackends.All.Contains(draft.Backend))
        {
            throw new ArgumentException($"Unknown model backend '{draft.Backend}'.", nameof(draft));
        }

        if (!ModelStrategies.All.Contains(draft.Strategy))
        {
            throw new ArgumentException($"Unknown endpoint strategy '{draft.Strategy}'.", nameof(draft));
        }

        foreach (var (key, value) in draft.Toggles)
        {
            SettingsWriter.Set(_path, key, value);
        }

        SettingsWriter.SetText(_path, SettingKeys.ModelsBackend, draft.Backend);
        SettingsWriter.SetText(_path, SettingKeys.OllamaStrategy, draft.Strategy);
        WriteModelType(SettingKeys.CodeWorkDraftModelType, draft.DraftModelType);
        WriteModelType(SettingKeys.CodeWorkDifficultModelType, draft.DifficultModelType);
        WriteModelType(SettingKeys.ReviewPrompt, draft.ReviewPrompt);
    }

    // A blank model type removes the key, so the default applies.
    private void WriteModelType(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            SettingsWriter.Clear(_path, key);
        }
        else
        {
            SettingsWriter.SetText(_path, key, value.Trim());
        }
    }
}
