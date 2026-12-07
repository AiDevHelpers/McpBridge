using AiDevHelpers.Helpers.ModelServerHelper;

namespace AiDevHelpers.MCP.Core.Sessions;

/// <summary>Condenses a long session blob into the quick-restore summary.</summary>
public interface ISessionDistiller
{
    /// <summary>Returns the summary. Throws when the model cannot produce one; nothing is stored in that case.</summary>
    Task<string> SummarizeAsync(string text, CancellationToken ct = default);
}

/// <summary>Summarizes through the model server (the HelperModel route used by the draft interceptor).</summary>
public sealed class ModelSessionDistiller(ModelServerGenerator generator) : ISessionDistiller
{
    public const string Model = "HelperModel";
    private const int TimeoutSeconds = 60;

    public async Task<string> SummarizeAsync(string text, CancellationToken ct = default)
    {
        const string system = "You condense coding-session context. Keep goals, decisions, open items and file names.";
        string prompt = "Condense this session context to at most 400 tokens so the work can be resumed:\n\n" + text;
        ModelReply reply = await generator.GenerateAsync(Model, prompt, system, TimeoutSeconds, ct);
        if (!reply.Ok || string.IsNullOrWhiteSpace(reply.Text))
        {
            throw new InvalidOperationException(reply.Error ?? Strings.Get("SessionModelNoSummary"));
        }

        return reply.Text;
    }
}

/// <summary>The token estimate used for savings: words times 1.3, rounded up, at least one for non-empty text.</summary>
public static class TokenEstimate
{
    public static long Of(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return Math.Max(1, (long)Math.Ceiling(words * 1.3));
    }
}
