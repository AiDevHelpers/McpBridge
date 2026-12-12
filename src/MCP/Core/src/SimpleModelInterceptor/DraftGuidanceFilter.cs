using System.Text.Json;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.MCP.Core.SimpleModelInterceptor;

/// <summary>
/// Advisory draft-model step for build_adaptive_context, when intercepts.draftGuidance is on. When the draft model defers a
/// request (architecture or uncertain), the prompt is prefixed with the deferral text. It never answers the call or writes a
/// file. Any failure passes the call through unchanged.
/// </summary>
internal static class DraftGuidanceFilter
{
    public const string ToolName = "build_adaptive_context";

    public static bool ShouldIntercept(string? toolName) =>
        string.Equals(toolName, ToolName, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when intercepts.draftGuidance is on for this repo (or globally, when no repo is locked). Off by default.</summary>
    public static bool Enabled(string? repoRoot) =>
        new SettingsResolver(
            SettingsLocations.Global(),
            repoRoot is null ? null : SettingsLocations.Repo(repoRoot)).IsEnabled(SettingKeys.DraftGuidance);

    /// <summary>Returns true only when the prompt was changed.</summary>
    public static async Task<bool> ApplyAsync(
        string? toolName,
        IDictionary<string, JsonElement>? arguments,
        Func<string, CancellationToken, Task<SimpleModelServerInterceptionResult>> advise,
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

        SimpleModelServerInterceptionResult result;
        try
        {
            result = await advise(prompt, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }

        if (!result.IsDeferred)
        {
            return false;
        }

        arguments["prompt"] = JsonSerializer.SerializeToElement($"{result.Summary}\n\n---\n\n{prompt}");
        arguments["_simpleModelServerIntercepted"] = JsonSerializer.SerializeToElement(true);
        if (result.NeedsArchitectureHelp)
        {
            arguments["_needsArchitectureHelp"] = JsonSerializer.SerializeToElement(true);
        }

        return true;
    }
}
