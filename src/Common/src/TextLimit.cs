namespace AiDevHelpers.Common;

/// <summary>Shortens text for logs, tool output and messages.</summary>
public static class TextLimit
{
    /// <summary>Keeps the last <paramref name="maxChars"/> characters. A non-empty <paramref name="marker"/> is put in front when text is cut.</summary>
    public static string Tail(string text, int maxChars, string marker = "")
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        return marker + text[^maxChars..];
    }

    /// <summary>Keeps the first <paramref name="maxChars"/> characters and appends an ellipsis when text is cut.</summary>
    public static string Truncate(string text, int maxChars)
    {
        return text.Length <= maxChars ? text : text[..maxChars] + "…";
    }
}
