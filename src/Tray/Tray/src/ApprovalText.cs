namespace AiDevHelpers.Tray;

/// <summary>Wording for the approval dialog that depends on the tool's danger level.</summary>
public static class ApprovalText
{
    /// <summary>
    /// The heading line. A Low tool is not called dangerous; any other level, or none given, keeps the stronger wording.
    /// </summary>
    public static string Prompt(string level) =>
        Strings.Get(string.Equals(level?.Trim(), "Low", StringComparison.OrdinalIgnoreCase) ? "ApprovalPromptLow" : "ApprovalPrompt");
}
