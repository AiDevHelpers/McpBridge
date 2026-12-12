namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Compares the symbols of changed C# files with their text at the merge base, by documentation comment ID and signature.</summary>
public static class SymbolDiff
{
    private static readonly SecretScanner Scanner = new();

    public static IReadOnlyList<SymbolChange> Compute(ChangeSet set)
    {
        var changes = new List<SymbolChange>();
        if (set.TopLevel is null)
            return changes;

        foreach (var file in set.Files.Where(f => f.FullPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            var current = file.Status != "D" && File.Exists(file.FullPath) ? Symbols(File.ReadAllText(file.FullPath)) : [];
            var relative = Path.GetRelativePath(set.TopLevel, file.FullPath);
            var baseText = file.Status == "A" || set.MergeBase is null ? null : GitRepo.Show(set.TopLevel, set.MergeBase, relative);
            var before = baseText is null ? [] : Symbols(baseText);

            foreach (var symbol in current.Values.Where(s => !before.ContainsKey(s.Key)))
                changes.Add(new SymbolChange(SymbolChangeKind.Added, symbol.Key, symbol.Name, symbol.Kind, file.FullPath));

            foreach (var symbol in before.Values.Where(s => !current.ContainsKey(s.Key)))
                changes.Add(new SymbolChange(SymbolChangeKind.Removed, symbol.Key, symbol.Name, symbol.Kind, file.FullPath));

            foreach (var symbol in current.Values.Where(s => before.TryGetValue(s.Key, out var old) && old.Signature != s.Signature))
                changes.Add(new SymbolChange(SymbolChangeKind.Modified, symbol.Key, symbol.Name, symbol.Kind, file.FullPath));
        }

        return changes.OrderBy(c => c.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
    }

    private static Dictionary<string, ExtractedSymbol> Symbols(string source) =>
        SyntaxSymbolExtractor.Extract(source, Scanner).Symbols
            .Where(s => s.Kind is not ("literal" or "config"))
            .GroupBy(s => s.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
}
