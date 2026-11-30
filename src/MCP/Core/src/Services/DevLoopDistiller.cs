using AiDevHelpers.Helpers.ModelServerHelper;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Shortens dev-loop output (diffs, failing tests, lint findings) with the local model. Returns null when no model
/// answers, so callers fall back to the raw text instead of failing.
/// </summary>
internal static class DevLoopDistiller
{
    /// <summary>Shared model client for the dev-loop tools; created on first use, so a missing model costs nothing until needed.</summary>
    public static readonly Lazy<ModelServerClient> Client = new(() => ModelServerClient.CreateDefault());

    /// <summary>Caps raw output returned to the caller, so a chatty command cannot flood the context.</summary>
    public const int MaxRawChars = 20_000;

    /// <summary>Returns <paramref name="text"/>, cut to <see cref="MaxRawChars"/> with a note on how much was dropped.</summary>
    public static string Capped(string text) =>
        text.Length <= MaxRawChars
            ? text
            : text[..MaxRawChars] + "\n" + Strings.Format("DevLoopTruncated", text.Length - MaxRawChars);

    /// <summary>Asks the local model to summarize <paramref name="raw"/> under <paramref name="instruction"/>.</summary>
    public static async Task<string?> SummarizeAsync(
        ModelServerClient client, string instruction, string raw, CancellationToken ct)
    {
        try
        {
            string? model = await client.PickModelAsync(ct);
            if (model is null)
            {
                return null;
            }

            string text = await client.GenerateAsync(model, instruction, raw, ct);
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
