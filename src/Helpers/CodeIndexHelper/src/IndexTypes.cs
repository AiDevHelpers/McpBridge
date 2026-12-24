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

    /// <summary>Every file is parsed and its links are known: base types, DI registrations and test-to-subject links, resolved by name.</summary>
    L2 = 3,
}

/// <summary>A link found in syntax: <c>base</c> (type to base type or interface), <c>di</c> (service to implementation) or <c>tests</c> (test class to subject). Targets are simple names, resolved when queried.</summary>
internal sealed record ExtractedEdge(string Kind, string? FromKey, string FromName, string ToName, int Line);

/// <summary>A symbol linked to a seed, and how: BaseOf, Derives, Implementation, Service, Tests or TestedBy.</summary>
internal sealed record RelatedSymbol(SymbolHit Hit, string Relation);

/// <summary>Sent with every query answer so a caller knows how complete the index was.</summary>
public sealed record Completeness(IndexLayer Layer, int FilesIndexed, int FilesTotal, int PendingEdges);

/// <summary>One ranked symbol. <see cref="KeyExact"/> is false when the key was built from syntax and may differ from the semantic documentation comment ID.</summary>
public sealed record SymbolHit(string Key, bool KeyExact, string Name, string Kind, string Signature, string? Summary, string FilePath, int Line, double Score);

public sealed record QueryResult(IReadOnlyList<SymbolHit> Hits, Completeness Completeness);

/// <summary>What one indexing pass did: files parsed, files skipped as unchanged, and files read and hashed (a warm run hashes none).</summary>
public sealed record IndexRunResult(int FilesParsed, int FilesSkipped, int FilesHashed = 0, int FilesReused = 0, int FilesWithBridgeKeys = 0);

public sealed record SolutionRun(string Solution, IndexRunResult Result);

/// <summary>The folders chats are working in now. While there are any, the indexer works only on their repositories.</summary>
public interface IActiveFolders
{
    IReadOnlyCollection<string> Folders { get; }

    event Action? Changed;
}

/// <summary>Where a solution stands in the indexer.</summary>
public enum SolutionState
{
    Queued,
    Indexing,
    Done,
    Failed,
    Waiting,
}

/// <summary>A solution the indexer knows and how far it is. <paramref name="FilesTotal"/> is -1 until its files have been counted.</summary>
public sealed record SolutionProgress(string Solution, SolutionState State, int FilesIndexed, int FilesTotal);

public enum IndexEventKind
{
    ScanStarted,
    SolutionIndexed,
    Paused,
    Resumed,
    Error,
}

/// <summary>Progress from the background indexer, for the tray and logs.</summary>
public sealed record IndexEvent(IndexEventKind Kind, string? Solution, IndexRunResult? Result, string? Message);

/// <summary>A secret-like value that was kept out of the index: where it is and which rule fired, never the value.</summary>
public sealed record IndexFinding(string FilePath, int Line, string RuleId);

/// <summary>A symbol found by syntax alone, before it is stored. <paramref name="Text"/> holds the searchable words of a literal or config value.</summary>
internal sealed record ExtractedSymbol(string Key, bool KeyExact, string Name, string Kind, string Signature, int Line, string? Summary = null, string? Text = null);

internal sealed record ExtractedFinding(int Line, string RuleId);

internal sealed record ExtractionResult(IReadOnlyList<ExtractedSymbol> Symbols, IReadOnlyList<ExtractedFinding> Findings);
