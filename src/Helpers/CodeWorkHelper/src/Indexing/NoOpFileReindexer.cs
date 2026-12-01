namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>
///     The symbol index is deferred; this keeps PatchEngine's re-index call a no-op until a later slice adds the real index.
/// </summary>
public sealed class NoOpFileReindexer : IFileReindexer
{
    public Task<IndexStats> IndexFileAsync(string root, string relPath, CancellationToken ct = default)
    {
        return Task.FromResult(new IndexStats());
    }
}
