using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Data.Core;
using AiDevHelpers.MCP.Core.Semantic;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Semantic index over a repo's text files: embedded line windows, searched by meaning. Indexing is incremental; an
/// unchanged window is not embedded again. Embeddings come from the model server.
/// </summary>
[ToolCategory("semantic-index")]
[McpServerToolType]
internal sealed class SemanticIndexTools(SemanticIndexRuntime runtime)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Build or update the semantic index of a repo's text files. Unchanged windows are kept; build folders and binaries are skipped. Refused while index_pause is on.")]
    public async Task<string> IndexRepo(
        [Description("Full path of the repo root folder")] string root,
        CancellationToken ct = default)
    {
        return await RunIndexAsync(root, ct);
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Re-index a repo after files changed. The index is incremental, so this reads the whole root and embeds only the windows whose text changed. Refused while index_pause is on.")]
    public async Task<string> IndexFilesChanged(
        [Description("Full path of the repo root folder")] string root,
        CancellationToken ct = default)
    {
        return await RunIndexAsync(root, ct);
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Show how many index windows a repo has and whether indexing is paused.")]
    public async Task<string> IndexStatus(
        [Description("Full path of the repo root folder")] string root,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(root))
        {
            return Json(new { ok = false, error = Strings.Format("SemanticRootNotFound", root) });
        }

        await runtime.EnsureReadyAsync();
        int chunks = await runtime.Service.CountChunksAsync(root, ct);
        return Json(new { ok = true, chunks, paused = runtime.Paused });
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Pause or resume semantic indexing. While paused, index_repo and index_files_changed refuse to run; searches still work.")]
    public Task<string> IndexPause(
        [Description("true to pause, false to resume")] bool paused = true)
    {
        runtime.SetPaused(paused);
        return Task.FromResult(Json(new { ok = true, paused }));
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Search a repo's semantic index by meaning. Returns the best matching windows with file path, line range and score.")]
    public async Task<string> SemanticGrep(
        [Description("Full path of the repo root folder that was indexed")] string root,
        [Description("What to look for, in plain words or code")] string query,
        [Description("How many hits to return; default 5")] int topK = 5,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Json(new { ok = false, error = Strings.Get("SemanticQueryEmpty") });
        }

        await runtime.EnsureReadyAsync();
        IReadOnlyList<SemanticHit> hits = await runtime.Service.SearchAsync(root, query, Math.Clamp(topK, 1, 50), ct);
        return Json(new
        {
            ok = true,
            count = hits.Count,
            hits = hits.Select(h => new { path = h.RelativePath, startLine = h.StartLine, endLine = h.EndLine, score = h.Score, text = h.Text }),
        });
    }

    private async Task<string> RunIndexAsync(string root, CancellationToken ct)
    {
        if (runtime.Paused)
        {
            return Json(new { ok = false, error = Strings.Get("SemanticIndexPaused") });
        }

        if (!Directory.Exists(root))
        {
            return Json(new { ok = false, error = Strings.Format("SemanticRootNotFound", root) });
        }

        await runtime.EnsureReadyAsync();
        IReadOnlyList<SourceFile> files = RepoFileReader.Read(root);
        IndexRunStats stats = await runtime.Service.IndexAsync(root, files, ct);
        return Json(new { ok = true, files = files.Count, stats.ChunksTotal, stats.ChunksEmbedded, stats.ChunksRemoved });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, JsonOptions);
}
