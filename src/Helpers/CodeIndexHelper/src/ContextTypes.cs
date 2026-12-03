namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>One piece of code in a context pack, with the reasons it was included.</summary>
public sealed record ContextEntry(string Key, string Name, string Kind, string Signature, string? Summary, string FilePath, int Line, double Score, IReadOnlyList<string> Why);

/// <summary>Code relevant to a task, packed to a token budget. <see cref="Truncated"/> is true when entries were left out for space.</summary>
public sealed record ContextPack(IReadOnlyList<ContextEntry> Entries, Completeness Completeness, int BudgetTokens, int UsedTokens, bool Truncated);

/// <summary>One symbol and, for a type, its members.</summary>
public sealed record SymbolDetail(ContextEntry Symbol, IReadOnlyList<ContextEntry> Members, Completeness Completeness);
