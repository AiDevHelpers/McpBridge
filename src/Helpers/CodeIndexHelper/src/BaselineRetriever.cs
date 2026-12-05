using System.Text.RegularExpressions;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>The naive baseline every later retriever must beat: rank file paths by how many query words appear in the path.</summary>
public sealed class BaselineRetriever : IRetriever
{
    private static readonly Regex WordPattern = new("[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "to", "for", "of", "in", "and", "fix", "add", "update",
    };

    private readonly List<(string Path, string[] Words)> _entries;

    public BaselineRetriever(IReadOnlyList<string> paths)
    {
        _entries = paths.Select(path => (path, Words(path))).ToList();
    }

    public IReadOnlyList<string> Search(string query, int k)
    {
        var queryWords = Words(query).Where(word => !StopWords.Contains(word)).Distinct().ToArray();
        if (queryWords.Length == 0 || k <= 0)
            return [];

        return _entries
            .Select(entry => (entry.Path, Score: queryWords.Count(q => entry.Words.Any(w => w.Contains(q, StringComparison.Ordinal)))))
            .Where(scored => scored.Score > 0)
            .OrderByDescending(scored => scored.Score)
            .ThenBy(scored => scored.Path, StringComparer.Ordinal)
            .Take(k)
            .Select(scored => scored.Path)
            .ToList();
    }

    private static string[] Words(string text) =>
        WordPattern.Matches(text).Select(match => match.Value.ToLowerInvariant()).ToArray();
}
