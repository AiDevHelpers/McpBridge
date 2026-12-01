namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>
///     Minimal seam for re-indexing a single file after it is written.
///     Lets consumers like <c>PatchEngine</c> depend on just the re-index call
///     rather than the workspace index service that a later slice adds, which keeps them
///     testable without the heavy indexing dependency graph.
/// </summary>
public interface IFileReindexer
{
    Task<IndexStats> IndexFileAsync(string root, string relPath, CancellationToken ct = default);
}
