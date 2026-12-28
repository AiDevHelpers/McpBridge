using System.Globalization;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>The values the Config page's global settings form shows and saves.</summary>
public sealed record GlobalSettingsDraft(
    IDictionary<string, bool> Toggles,
    string Backend,
    string Strategy,
    string DraftModelType,
    string DifficultModelType,
    string PlanOrchestratorModelType,
    int MaxConcurrentUnits,
    string ReviewPrompt,
    string RequestTemplate,
    string ImplementationPrompt,
    string ImplementationReviewPrompt,
    int RecheckLimit);

/// <summary>
/// The global settings form on the Config page: every toggle, the model backend and endpoint strategy, and the code_work and plan
/// orchestrator model types. Secret and list-valued keys (ollama.endpoints, modelServer.modelTypes) are not on the form. Only the tray writes the file,
/// and it keeps every other key in it.
/// </summary>
public sealed class GlobalSettingsForm
{
    /// <summary>Every global key the form shows: the toggles, the backend and strategy, and the code_work and plan orchestrator model types.</summary>
    public static IReadOnlyList<string> FormKeys { get; } =
    [
        .. SettingKeys.Defaults.Keys,
        SettingKeys.ModelsBackend,
        SettingKeys.OllamaStrategy,
        SettingKeys.CodeWorkDraftModelType,
        SettingKeys.CodeWorkDifficultModelType,
        SettingKeys.PlanOrchestratorModelType,
        SettingKeys.PlanMaxConcurrentUnits,
        SettingKeys.ReviewPrompt,
        SettingKeys.ReviewRequestTemplate,
        SettingKeys.ImplementationPrompt,
        SettingKeys.ImplementationReviewPrompt,
        SettingKeys.ReviewRecheckLimit,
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
            SettingsFile.LoadText(_path, SettingKeys.PlanOrchestratorModelType) ?? string.Empty,
            PlanConcurrency.Parse(SettingsFile.LoadText(_path, SettingKeys.PlanMaxConcurrentUnits)),
            SettingsFile.LoadText(_path, SettingKeys.ReviewPrompt) ?? SettingsResolver.DefaultReviewPrompt,
            SettingsFile.LoadText(_path, SettingKeys.ReviewRequestTemplate) ?? SettingsResolver.DefaultPlanReviewRequest,
            SettingsFile.LoadText(_path, SettingKeys.ImplementationPrompt) ?? SettingsResolver.DefaultImplementationPrompt,
            SettingsFile.LoadText(_path, SettingKeys.ImplementationReviewPrompt) ?? SettingsResolver.DefaultImplementationReviewPrompt,
            PlanRechecks.TryParse(SettingsFile.LoadText(_path, SettingKeys.ReviewRecheckLimit)) ?? PlanRechecks.Default);
    }

    /// <summary>Writes the draft. Refuses a backend or strategy outside its list before it writes anything.</summary>
    public void Save(GlobalSettingsDraft draft)
    {
        if (!string.IsNullOrWhiteSpace(draft.RequestTemplate) && !SettingsResolver.IsValidRequestTemplate(draft.RequestTemplate.Trim()))
        {
            throw new ArgumentException("The request template must contain {0}, {1}, {2} and {3}.", nameof(draft));
        }

        if (!ModelBackends.All.Contains(draft.Backend))
        {
            throw new ArgumentException($"Unknown model backend '{draft.Backend}'.", nameof(draft));
        }

        if (!ModelStrategies.All.Contains(draft.Strategy))
        {
            throw new ArgumentException($"Unknown endpoint strategy '{draft.Strategy}'.", nameof(draft));
        }

        if (draft.MaxConcurrentUnits < PlanConcurrency.Min || draft.MaxConcurrentUnits > PlanConcurrency.Max)
        {
            throw new ArgumentException($"Concurrent plan units must be {PlanConcurrency.Min} to {PlanConcurrency.Max}.", nameof(draft));
        }

        if (draft.RecheckLimit < PlanRechecks.Min || draft.RecheckLimit > PlanRechecks.Max)
        {
            throw new ArgumentException($"Re-review passes must be {PlanRechecks.Min} to {PlanRechecks.Max}.", nameof(draft));
        }

        foreach (var (key, value) in draft.Toggles)
        {
            SettingsWriter.Set(_path, key, value);
        }

        SettingsWriter.SetText(_path, SettingKeys.ModelsBackend, draft.Backend);
        SettingsWriter.SetText(_path, SettingKeys.OllamaStrategy, draft.Strategy);
        WriteModelType(SettingKeys.CodeWorkDraftModelType, draft.DraftModelType);
        WriteModelType(SettingKeys.CodeWorkDifficultModelType, draft.DifficultModelType);
        WriteModelType(SettingKeys.PlanOrchestratorModelType, draft.PlanOrchestratorModelType);
        WriteMaxConcurrentUnits(draft.MaxConcurrentUnits);
        WriteDefaultable(SettingKeys.ReviewPrompt, draft.ReviewPrompt, SettingsResolver.DefaultReviewPrompt);
        WriteDefaultable(SettingKeys.ReviewRequestTemplate, draft.RequestTemplate, SettingsResolver.DefaultPlanReviewRequest);
        WriteDefaultable(SettingKeys.ImplementationPrompt, draft.ImplementationPrompt, SettingsResolver.DefaultImplementationPrompt);
        WriteDefaultable(SettingKeys.ImplementationReviewPrompt, draft.ImplementationReviewPrompt, SettingsResolver.DefaultImplementationReviewPrompt);
        WriteRecheckLimit(draft.RecheckLimit);
    }

    // The default removes the key, so it stays live; any other value is stored as text.
    private void WriteRecheckLimit(int value)
    {
        if (value == PlanRechecks.Default)
        {
            SettingsWriter.Clear(_path, SettingKeys.ReviewRecheckLimit);
        }
        else
        {
            SettingsWriter.SetText(_path, SettingKeys.ReviewRecheckLimit, value.ToString(CultureInfo.InvariantCulture));
        }
    }

    // A blank or unchanged default removes the key, so the default stays live and follows later updates.
    private void WriteDefaultable(string key, string value, string defaultValue)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed == defaultValue)
        {
            SettingsWriter.Clear(_path, key);
        }
        else
        {
            SettingsWriter.SetText(_path, key, trimmed);
        }
    }

    // The default removes the key, so it stays live; any other value is stored as text.
    private void WriteMaxConcurrentUnits(int value)
    {
        if (value == PlanConcurrency.Default)
        {
            SettingsWriter.Clear(_path, SettingKeys.PlanMaxConcurrentUnits);
        }
        else
        {
            SettingsWriter.SetText(_path, SettingKeys.PlanMaxConcurrentUnits, value.ToString(CultureInfo.InvariantCulture));
        }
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
