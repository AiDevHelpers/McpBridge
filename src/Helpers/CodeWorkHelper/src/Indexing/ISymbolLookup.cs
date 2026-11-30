namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>Symbol lookup used by planning for context. The real index is deferred; see <see cref="EmptySymbolLookup" />.</summary>
public interface ISymbolLookup
{
    Task<IReadOnlyList<SymbolEntry>> FindSymbolAsync(string name, string workspaceRoot, CancellationToken ct = default);
}
