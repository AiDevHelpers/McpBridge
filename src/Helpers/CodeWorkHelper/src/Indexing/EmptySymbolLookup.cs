namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>Returns no symbols. The symbol index is deferred to a later slice, so planning gets no symbol context yet.</summary>
public sealed class EmptySymbolLookup : ISymbolLookup
{
    public Task<IReadOnlyList<SymbolEntry>> FindSymbolAsync(string name, string workspaceRoot, CancellationToken ct = default)
    {
        return Task.FromResult<IReadOnlyList<SymbolEntry>>([]);
    }
}
