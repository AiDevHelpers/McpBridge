namespace AiDevHelpers.MCP.Core.SimpleModelInterceptor;

/// <summary>Fast keyword scan for code-build requests. No model call.</summary>
public static class DraftIntent
{
    private static readonly string[] PositiveSignals =
    [
        "create", "add", "implement", "build", "write", "generate", "scaffold",
        "new class", "new method", "new file", "new interface", "new service",
        "add feature", "add support", "add a", "add an"
    ];

    private static readonly string[] NegativeSignals =
    [
        "explain", "why does", "what is", "how does", "show me", "list", "describe",
        "what are", "tell me", "summarize", "what's wrong", "debug"
    ];

    /// <summary>True when the prompt asks for code to be built, not explained or debugged.</summary>
    public static bool IsCodeBuildIntent(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return false;
        }

        return !NegativeSignals.Any(s => prompt.Contains(s, StringComparison.OrdinalIgnoreCase))
            && PositiveSignals.Any(s => prompt.Contains(s, StringComparison.OrdinalIgnoreCase));
    }
}
