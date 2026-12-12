using System.Text.RegularExpressions;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Splits identifiers, paths and queries into lowercase words so "RingAuthenticator" matches "ring auth".</summary>
internal static partial class NameTokenizer
{
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "to", "for", "of", "in", "and", "fix", "add", "update",
    };

    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")]
    private static partial Regex WordPattern();

    public static IEnumerable<string> Words(string text) =>
        WordPattern().Matches(text).Select(m => m.Value.ToLowerInvariant());

    public static IEnumerable<string> QueryWords(string text) =>
        Words(text).Where(w => !StopWords.Contains(w)).Distinct();

    /// <summary>The words of a name, joined by spaces, for the full-text column.</summary>
    public static string Join(string text) => string.Join(' ', Words(text));
}
