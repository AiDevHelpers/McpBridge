namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>How much of a solution the index has covered so far. Each layer is usable alone.</summary>
public enum IndexLayer
{
    /// <summary>Nothing is known about the solution.</summary>
    None = 0,

    /// <summary>Solution, project and file lists only; some files are not parsed yet.</summary>
    L0 = 1,

    /// <summary>Every file is parsed (syntax only): types, members, signatures.</summary>
    L1 = 2,
}

/// <summary>Sent with every query answer so a caller knows how complete the index was.</summary>
public sealed record Completeness(IndexLayer Layer, int FilesIndexed, int FilesTotal, int PendingEdges);

/// <summary>One ranked symbol. <see cref="KeyExact"/> is false when the key was built from syntax and may differ from the semantic documentation comment ID.</summary>
public sealed record SymbolHit(string Key, bool KeyExact, string Name, string Kind, string Signature, string FilePath, int Line, double Score);

public sealed record QueryResult(IReadOnlyList<SymbolHit> Hits, Completeness Completeness);

public sealed record IndexRunResult(int FilesParsed, int FilesSkipped);

/// <summary>A symbol found by syntax alone, before it is stored.</summary>
internal sealed record ExtractedSymbol(string Key, bool KeyExact, string Name, string Kind, string Signature, int Line);
