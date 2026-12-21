using System.Text.Json;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.MCP.Core.Instructions;

namespace AiDevHelpers.MCP.Core.ContextClean;

/// <summary>The cleaned prompt and the task type the cleaner classified it as.</summary>
internal sealed record CleanedPrompt(string Text, TaskType? TaskType);

/// <summary>Cleans a natural-language prompt. The real implementation is <see cref="ContextCleanerPromptCleaner" />.</summary>
internal interface IPromptCleaner
{
    Task<CleanedPrompt> CleanAsync(string prompt, string[]? history, CancellationToken ct);
}

/// <summary>
/// Cleans the prompt of build_adaptive_context before the tool runs, when intercepts.contextClean is on. This is step 1 of
/// AiDevHelpers's ContextInterceptMiddleware: context cleaning, then the task-type instruction doc. The advisory draft-model
/// step is unit 3d and is not here. Any failure passes the call through unchanged.
/// </summary>
internal static class ContextCleanFilter
{
    public const string ToolName = "build_adaptive_context";

    public static bool ShouldIntercept(string? toolName) =>
        string.Equals(toolName, ToolName, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when intercepts.contextClean is on for this repo (or globally, when no repo is locked).</summary>
    public static bool Enabled(string? repoRoot) =>
        new SettingsResolver(
            SettingsLocations.Global(),
            repoRoot is null ? null : SettingsLocations.Repo(repoRoot)).IsEnabled(SettingKeys.ContextClean);

    /// <summary>
    /// Rewrites arguments["prompt"] with the cleaned text, plus the task-type doc ahead of it, and drops "history" (folded into the
    /// prompt). Returns true only when the prompt changed.
    /// </summary>
    public static async Task<bool> ApplyAsync(
        string? toolName,
        IDictionary<string, JsonElement>? arguments,
        IPromptCleaner cleaner,
        Func<TaskType, string?> injectDoc,
        CancellationToken ct)
    {
        if (!ShouldIntercept(toolName) || arguments is null)
        {
            return false;
        }

        if (!arguments.TryGetValue("prompt", out JsonElement promptNode) || promptNode.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string prompt = promptNode.GetString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return false;
        }

        string[]? history = arguments.TryGetValue("history", out JsonElement historyNode) && historyNode.ValueKind == JsonValueKind.Array
            ? historyNode.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray()
            : null;

        string cleaned;
        try
        {
            CleanedPrompt result = await cleaner.CleanAsync(prompt, history, ct).ConfigureAwait(false);
            cleaned = result.Text;
            if (result.TaskType is { } taskType && injectDoc(taskType) is { Length: > 0 } doc)
            {
                cleaned = $"<!-- aidevhelpers:injected-instructions ({taskType}) -->\n{doc.Trim()}\n<!-- /aidevhelpers:injected-instructions -->\n\n{cleaned}";
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(cleaned) || cleaned == prompt)
        {
            return false;
        }

        arguments["prompt"] = JsonSerializer.SerializeToElement(cleaned);
        _ = arguments.Remove("history");
        return true;
    }
}

/// <summary>Adapts <see cref="ContextCleanerService" /> to <see cref="IPromptCleaner" />.</summary>
internal sealed class ContextCleanerPromptCleaner(ContextCleanerService cleaner) : IPromptCleaner
{
    public async Task<CleanedPrompt> CleanAsync(string prompt, string[]? history, CancellationToken ct)
    {
        PipelineResult result = await cleaner.CleanContextAsync(prompt, history).ConfigureAwait(false);
        return new CleanedPrompt(result.ContextText, result.Summary.TaskType);
    }
}
