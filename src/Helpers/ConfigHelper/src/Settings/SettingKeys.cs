namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>Toggle keys and their defaults. Intercepts are on unless a repo or the global file turns them off.</summary>
public static class SettingKeys
{
    public const string ContextClean = "intercepts.contextClean";
    public const string DraftGuidance = "intercepts.draftGuidance";
    public const string DebuggerTelemetry = "intercepts.debuggerTelemetry";
    public const string InstructionStore = "skills.instructionStore";

    /// <summary>Skill toggle: build_adaptive_context. On unless turned off.</summary>
    public const string SkillAdaptiveContext = "skills.adaptiveContext";

    /// <summary>Skill toggle: process_list and process_kill (ManagedProcessTools). On unless turned off.</summary>
    public const string SkillProcessTools = "skills.processTools";

    /// <summary>Skill toggle: the WSL tools (wsl_status, wsl_health, wsl_run, wsl_do, wsl_debug_setup). On unless turned off.</summary>
    public const string SkillWslTools = "skills.wslTools";

    /// <summary>List-valued key (not a toggle): the Ollama endpoints. A repo list replaces the global list.</summary>
    public const string OllamaEndpoints = "ollama.endpoints";

    /// <summary>Text value (not a toggle): how a call picks an Ollama endpoint: failover, round-robin or explicit.</summary>
    public const string OllamaStrategy = "ollama.strategy";

    /// <summary>Text value, global only (not a toggle): the model backend the tray shows, simpleModelServer or ollama.</summary>
    public const string ModelsBackend = "models.backend";

    /// <summary>Server-level code_work toggle (global file only; a repo file cannot turn it on). Off until set.</summary>
    public const string CodeWorkEnabled = "codeWork.enabled";

    /// <summary>Text value, global only: the model type that drafts ordinary code_work steps.</summary>
    public const string CodeWorkDraftModelType = "codeWork.draftModelType";

    /// <summary>Text value, global only: the model type that drafts code_work steps marked difficult.</summary>
    public const string CodeWorkDifficultModelType = "codeWork.difficultModelType";

    /// <summary>Text value, global only: the model type that runs each unit of a plan as its task orchestrator (default plan-orchestrator, a chat type for Haiku).</summary>
    public const string PlanOrchestratorModelType = "plan.orchestratorModelType";

    /// <summary>Text value, global only: how many plan units may run at the same time, 1 to 8, default 4.</summary>
    public const string PlanMaxConcurrentUnits = "plan.maxConcurrentUnits";

    /// <summary>Object value (not a toggle), global only: model types by name, each {"target": "router" or "chat", "model": name}.</summary>
    public const string ModelServerModelTypes = "modelServer.modelTypes";

    /// <summary>Text value, global only: the folder that holds a worktree per branch (for example F:\wt). A repo's worktreeRoot in repo-rules.json wins.</summary>
    public const string WorktreeRoot = "worktree.root";

    /// <summary>Every key that is not a bool toggle.</summary>
    /// <summary>Text value, global or per repo: the prompt the plan review sends. A repo value overrides the global one; an empty repo value is ignored.</summary>
    public const string ReviewPrompt = "review.prompt";

    /// <summary>Text value, global only: the template the plan review request is built from. Placeholders {0} prompt, {1} unit, {2} unit title, {3} unit body; all four are required.</summary>
    public const string ReviewRequestTemplate = "review.requestTemplate";

    /// <summary>Text value, global or per repo: the prompt that converts an approved plan into an implementation plan. A repo value overrides the global one; a blank repo value is ignored.</summary>
    public const string ImplementationPrompt = "plan.implementationPrompt";

    /// <summary>Text value, global or per repo: the prompt that reviews the implementation plan (stage 2). A repo value overrides the global one; a blank repo value is ignored.</summary>
    public const string ImplementationReviewPrompt = "plan.implementationReviewPrompt";

    /// <summary>Text value, global or per repo: how many re-review passes each review stage may run, 1 to 10, default 4 (see PlanRechecks). A repo value that does not parse falls back to the global one.</summary>
    public const string ReviewRecheckLimit = "plan.reviewRecheckLimit";

    public static IReadOnlySet<string> ValueKeys { get; } = new HashSet<string>(StringComparer.Ordinal) { OllamaEndpoints, OllamaStrategy, ModelsBackend, CodeWorkDraftModelType, CodeWorkDifficultModelType, PlanOrchestratorModelType, PlanMaxConcurrentUnits, ModelServerModelTypes, WorktreeRoot, ReviewPrompt, ReviewRequestTemplate, ImplementationPrompt, ImplementationReviewPrompt, ReviewRecheckLimit };

    /// <summary>Toggles that only the global file may set. Per-repo settings tabs do not list them.</summary>
    public static IReadOnlySet<string> GlobalOnlyToggles { get; } = new HashSet<string>(StringComparer.Ordinal) { CodeWorkEnabled };

    public static IReadOnlyDictionary<string, bool> Defaults { get; } = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        [ContextClean] = true,
        [DraftGuidance] = false,
        [DebuggerTelemetry] = true,
        [InstructionStore] = true,
        [SkillAdaptiveContext] = true,
        [SkillProcessTools] = true,
        [SkillWslTools] = true,
        [CodeWorkEnabled] = false,
    };
}

