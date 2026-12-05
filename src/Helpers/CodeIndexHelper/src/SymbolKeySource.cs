namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>A declaration as a compiler sees it: its documentation comment ID, the name written in the source, and the line of that name.</summary>
public sealed record SymbolKeyHint(string Key, string Name, int Line);

/// <summary>
/// A second source of symbol keys, preferred over the syntax-built ones when it can answer. The Visual Studio bridge is one:
/// it reads documentation comment IDs from the open solution's compilation, so they are exact. The index keeps everything else
/// (names, signatures, literals, links) from its own syntax pass and only swaps in the keys.
/// </summary>
public interface ISymbolKeySource
{
    /// <summary>The declarations of one file, or null when this source cannot answer for the solution or file, in which case the syntax keys stay.</summary>
    IReadOnlyList<SymbolKeyHint>? GetKeys(string solutionPath, string filePath);
}

internal static class SymbolKeys
{
    /// <summary>Gives each declaration the hint with the same name on the same line. Literals and config values have no declaration and are left alone.</summary>
    public static (IReadOnlyList<ExtractedSymbol> Symbols, int Replaced) Apply(IReadOnlyList<ExtractedSymbol> symbols, IReadOnlyList<SymbolKeyHint> hints)
    {
        var byPlace = hints.GroupBy(h => (h.Name, h.Line)).ToDictionary(g => g.Key, g => g.First().Key);
        var replaced = 0;
        var result = new List<ExtractedSymbol>(symbols.Count);
        foreach (var symbol in symbols)
        {
            if (symbol.Kind is not ("literal" or "config") && byPlace.TryGetValue((symbol.Name, symbol.Line), out var key))
            {
                result.Add(symbol with { Key = key, KeyExact = true });
                replaced++;
            }
            else
            {
                result.Add(symbol);
            }
        }

        return (result, replaced);
    }
}
