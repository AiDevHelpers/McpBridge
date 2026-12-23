namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>The egress pass: nothing secret-like leaves in a response, whatever the index held.</summary>
public static class SecretScannerEgress
{
    public static QueryResult Redact(this SecretScanner scanner, QueryResult result) =>
        result with
        {
            Hits = result.Hits
                .Select(h => h with
                {
                    Key = scanner.Redact(h.Key),
                    Name = scanner.Redact(h.Name),
                    Signature = scanner.Redact(h.Signature),
                    Summary = h.Summary is null ? null : scanner.Redact(h.Summary),
                    FilePath = scanner.Redact(h.FilePath),
                })
                .ToList(),
        };

    /// <summary>The egress pass for a context entry.</summary>
    public static ContextEntry Redact(this SecretScanner scanner, ContextEntry entry) =>
        entry with
        {
            Key = scanner.Redact(entry.Key),
            Name = scanner.Redact(entry.Name),
            Signature = scanner.Redact(entry.Signature),
            Summary = entry.Summary is null ? null : scanner.Redact(entry.Summary),
            FilePath = scanner.Redact(entry.FilePath),
            Why = entry.Why.Select(scanner.Redact).ToList(),
        };
}
