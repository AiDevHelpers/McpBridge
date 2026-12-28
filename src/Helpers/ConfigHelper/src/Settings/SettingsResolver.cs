namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>The effective value of every key, with the problems found in the files.</summary>
public sealed record SettingsSnapshot(IReadOnlyDictionary<string, bool> Values, IReadOnlyList<string> Problems);

/// <summary>Which layer supplied a value.</summary>
public enum SettingSource
{
    Default,
    Global,
    Repo,
}

/// <summary>One key's effective value and the layer it came from.</summary>
public sealed record SettingValue(string Key, bool Value, SettingSource Source);

/// <summary>Where the global and per-repo settings files live.</summary>
public static class SettingsLocations
{
    /// <summary>%ProgramData%\AiDevHelpers\config.json.</summary>
    public static string Global() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "config.json");

    /// <summary>&lt;repoRoot&gt;\.aidevhelpers\config.json.</summary>
    public static string Repo(string repoRoot) => Path.Combine(repoRoot, ".aidevhelpers", "config.json");
}

/// <summary>
/// Merges defaults, then the global file, then the repo file, per key. Re-reads a file when its
/// last-write time changes, so a flag change takes effect without a restart.
/// </summary>
public sealed class SettingsResolver
{
    private readonly string _globalPath;
    private readonly string? _repoPath;
    private readonly object _gate = new();
    private SettingsSnapshot? _snapshot;
    private DateTime _globalStamp;
    private DateTime _repoStamp;

    public SettingsResolver(string globalPath, string? repoPath)
    {
        _globalPath = globalPath;
        _repoPath = repoPath;
    }

    public SettingsSnapshot Current()
    {
        lock (_gate)
        {
            var globalStamp = Stamp(_globalPath);
            var repoStamp = _repoPath is null ? DateTime.MinValue : Stamp(_repoPath);
            if (_snapshot is not null && globalStamp == _globalStamp && repoStamp == _repoStamp)
            {
                return _snapshot;
            }

            var global = SettingsFile.Load(_globalPath);
            var repo = _repoPath is null ? new SettingsLayer(new Dictionary<string, bool>(), []) : SettingsFile.Load(_repoPath);
            _snapshot = Merge(global, repo);
            _globalStamp = globalStamp;
            _repoStamp = repoStamp;
            return _snapshot;
        }
    }

    public bool IsEnabled(string key)
    {
        if (!SettingKeys.Defaults.ContainsKey(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }

        return Current().Values[key];
    }

    /// <summary>Every key with its effective value and the layer that set it, for config_resolve and config_read.</summary>
    public IReadOnlyList<SettingValue> Explain()
    {
        var snapshot = Current();
        var global = SettingsFile.Load(_globalPath).Values;
        var repo = _repoPath is null ? new Dictionary<string, bool>() : SettingsFile.Load(_repoPath).Values;

        return SettingKeys.Defaults.Keys
            .OrderBy(key => key, StringComparer.Ordinal)
            .Select(key => new SettingValue(
                key,
                snapshot.Values[key],
                repo.ContainsKey(key) ? SettingSource.Repo : global.ContainsKey(key) ? SettingSource.Global : SettingSource.Default))
            .ToList();
    }

    /// <summary>The Ollama endpoint list: the repo file's list when it has one, else the global list, else empty.</summary>
    public IReadOnlyList<OllamaEndpointSetting> OllamaEndpoints()
    {
        var repo = _repoPath is null ? null : SettingsFile.LoadEndpoints(_repoPath).Endpoints;
        return repo ?? SettingsFile.LoadEndpoints(_globalPath).Endpoints ?? [];
    }

    /// <summary>The Ollama strategy text: the repo file's value, else the global value, else "failover".</summary>
    public string OllamaStrategy()
    {
        var repo = _repoPath is null ? null : SettingsFile.LoadStrategy(_repoPath);
        return repo ?? SettingsFile.LoadStrategy(_globalPath) ?? "failover";
    }

    /// <summary>The review prompt when neither the repo nor the global file sets one.</summary>
    public const string DefaultReviewPrompt = "Review the plan unit for: correctness (wrong logic, wrong assumptions, unhandled edge cases); missing or weak tests (name each missing test, and any test that would still pass if the change were wrong); unclear or risky steps (ambiguous wording, wrong order, destructive or hard-to-undo actions, no rollback path); questions only the user can answer (decisions the plan does not settle; do not ask about anything the plan or code already answers).";

    /// <summary>The plan review request template when the global file does not set one (placeholders {0} to {3}, see SettingKeys.ReviewRequestTemplate).</summary>
    public const string DefaultPlanReviewRequest = "{0} Review unit {1} ({2}) of this plan. Reply with one finding per line as \"[high|medium|low] issue -- fix\", then one line per question as \"QUESTION: ...\". Unit body: {3}";

    /// <summary>True when the template has all four placeholders, {0} through {3}.</summary>
    public static bool IsValidRequestTemplate(string template) =>
        Enumerable.Range(0, 4).All(index => template.Contains("{" + index + "}", StringComparison.Ordinal));

    /// <summary>The plan review request template: the global non-blank value, else the default.</summary>
    public string ReviewRequestTemplate()
    {
        var global = SettingsFile.LoadText(_globalPath, SettingKeys.ReviewRequestTemplate);
        return string.IsNullOrWhiteSpace(global) || !IsValidRequestTemplate(global) ? DefaultPlanReviewRequest : global;
    }

    /// <summary>The review prompt: the repo file's non-empty value, else the global value, else the default.</summary>
    public string ReviewPrompt()
    {
        var repo = _repoPath is null ? null : SettingsFile.LoadText(_repoPath, SettingKeys.ReviewPrompt);
        if (!string.IsNullOrWhiteSpace(repo))
        {
            return repo;
        }

        var global = SettingsFile.LoadText(_globalPath, SettingKeys.ReviewPrompt);
        return string.IsNullOrWhiteSpace(global) ? DefaultReviewPrompt : global;
    }

    /// <summary>The default prompt that converts an approved plan into an implementation plan. It quotes the format PlanDocument reads: ## Units, then ### Unit N: Title numbered from 1, a Status: pending line, and - [ ] step lines.</summary>
    public const string DefaultImplementationPrompt = "Convert the approved plan into an implementation plan. Keep every unit, its title and its order. Reply with the implementation plan only, in this exact format, with no text before or after it:\n## Units\n\n### Unit 1: <title>\nStatus: pending\n\n- [ ] <step>\n- [ ] <step>\n\n### Unit 2: <title>\nStatus: pending\n\n- [ ] <step>\n\nNumber units from 1 with no gaps. Each step is one \"- [ ]\" line that a person or agent can check off. Do not add any other headings.";

    /// <summary>The default prompt for the implementation plan review (stage 2). It asks for the same finding and question lines as the plan review.</summary>
    public const string DefaultImplementationReviewPrompt = "Review the implementation plan for: correctness (wrong logic, wrong assumptions, unhandled edge cases); missing or weak tests; unclear or risky steps (wrong order, destructive or hard-to-undo actions, no rollback path); questions only the user can answer (decisions the plan does not settle).";

    /// <summary>The implementation conversion prompt: the repo file's non-blank value, else the global value, else the default.</summary>
    public string ImplementationPrompt() => ResolveText(SettingKeys.ImplementationPrompt, DefaultImplementationPrompt);

    /// <summary>The implementation review prompt: the repo file's non-blank value, else the global value, else the default.</summary>
    public string ImplementationReviewPrompt() => ResolveText(SettingKeys.ImplementationReviewPrompt, DefaultImplementationReviewPrompt);

    /// <summary>The re-review pass limit: a repo value that parses wins, else a global value that parses, else PlanRechecks.Default.</summary>
    public int ReviewRecheckLimit()
    {
        var repo = _repoPath is null ? null : PlanRechecks.TryParse(SettingsFile.LoadText(_repoPath, SettingKeys.ReviewRecheckLimit));
        if (repo is int fromRepo)
        {
            return fromRepo;
        }

        return PlanRechecks.TryParse(SettingsFile.LoadText(_globalPath, SettingKeys.ReviewRecheckLimit)) ?? PlanRechecks.Default;
    }

    private string ResolveText(string key, string fallback)
    {
        var repo = _repoPath is null ? null : SettingsFile.LoadText(_repoPath, key);
        if (!string.IsNullOrWhiteSpace(repo))
        {
            return repo;
        }

        var global = SettingsFile.LoadText(_globalPath, key);
        return string.IsNullOrWhiteSpace(global) ? fallback : global;
    }

    /// <summary>The global model types (modelServer.modelTypes). Repo files are not read.</summary>
    public IReadOnlyDictionary<string, ModelTypeSettingValue> GlobalModelTypes() => SettingsFile.LoadModelTypes(_globalPath);

    /// <summary>A global text value, or <paramref name="fallback"/> when the global file does not set it. Repo files are not read.</summary>
    public string GlobalText(string key, string fallback) => SettingsFile.LoadText(_globalPath, key) ?? fallback;

    private static DateTime Stamp(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

    private static SettingsSnapshot Merge(SettingsLayer global, SettingsLayer repo)
    {
        var values = new Dictionary<string, bool>(SettingKeys.Defaults, StringComparer.Ordinal);
        foreach (var pair in global.Values)
        {
            values[pair.Key] = pair.Value;
        }

        foreach (var pair in repo.Values)
        {
            values[pair.Key] = pair.Value;
        }

        return new SettingsSnapshot(values, [.. global.Problems, .. repo.Problems]);
    }
}

