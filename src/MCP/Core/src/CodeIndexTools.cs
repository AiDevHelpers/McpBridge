using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Helpers.CodeIndexHelper;
using AiDevHelpers.MCP.Core.Services;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// A token-budgeted view of the code relevant to a task, with linked code and the reason each piece is in. The index
/// answers at once from whatever is indexed (every response says how complete it was) and never holds secrets.
/// </summary>
[ToolCategory("code-index")]
[McpServerToolType]
internal sealed class CodeIndexTools(IIdeBridge bridge, IOptions<CodeIndexOptions> options)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>Where unsaved editor text comes from; tests replace it.</summary>
    internal IBufferSource BufferSource { get; set; } = new VsBridgeBufferSource(bridge);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Find the code relevant to a task in one solution: ranked matches, then linked code (members, declaring type, the declaration holding a matched string), packed to a token budget. Every entry says why it is included, and the reply says how complete the index was.")]
    public string CodeContext(
        [Description("Full path of the .sln or .slnx file that scopes the search")] string solution,
        [Description("The task or question in plain words, for example: fix the ring auth")] string query,
        [Description("Token budget for the entries; default 2000, at most 20000")] int budget = CodeContextBuilder.DefaultBudgetTokens)
    {
        if (!ValidSolution(solution, out var error))
            return Json(new { ok = false, error });

        if (string.IsNullOrWhiteSpace(query))
            return Json(new { ok = false, error = Strings.Get("CodeIndexQueryEmpty") });

        using var index = OpenIndexed(solution);
        SyncEditorBuffers(index, solution);
        var pack = CodeContextBuilder.Build(index, solution, query, budget, ChangeSetBuilder.BuildContext(SolutionFolder(solution), BaseRefFor(solution)));
        return Json(new { ok = true, pack.Completeness, pack.BudgetTokens, pack.UsedTokens, pack.Truncated, count = pack.Entries.Count, entries = pack.Entries });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Get one symbol from the index by its id (the key in a code_context entry), with its members when it is a type.")]
    public string GetSymbol(
        [Description("Full path of the .sln or .slnx file that scopes the search")] string solution,
        [Description("The symbol id: a documentation comment ID such as T:Ns.Type")] string id)
    {
        if (!ValidSolution(solution, out var error))
            return Json(new { ok = false, error });

        if (string.IsNullOrWhiteSpace(id))
            return Json(new { ok = false, error = Strings.Get("CodeIndexIdEmpty") });

        using var index = OpenIndexed(solution);
        SyncEditorBuffers(index, solution);
        var detail = CodeContextBuilder.GetSymbol(index, solution, id.Trim());
        return detail is null
            ? Json(new { ok = false, error = Strings.Format("CodeIndexSymbolNotFound", id), completeness = index.Query(solution, string.Empty, 0).Completeness })
            : Json(new { ok = true, detail.Symbol, detail.Members, detail.Completeness });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("List what this worktree has changed against its base ref (committed since the merge base, uncommitted and untracked files) and the C# symbols added, removed or modified. Use it to see work in progress; code_context already ranks changed code higher.")]
    public string CodeChanges(
        [Description("Full path of the .sln or .slnx file whose worktree is compared")] string solution,
        [Description("Include the symbol-level diff of changed C# files; default true")] bool symbols = true)
    {
        if (!ValidSolution(solution, out var error))
            return Json(new { ok = false, error });

        var folder = SolutionFolder(solution);
        var set = ChangeSetBuilder.Build(folder, BaseRefFor(solution));
        if (set.TopLevel is null)
            return Json(new { ok = true, baseRef = set.BaseRef, note = Strings.Get("CodeIndexNoBase"), files = Array.Empty<object>(), symbols = Array.Empty<object>() });

        var scanner = new SecretScanner(options.Value.Triage());
        var files = set.Files.Select(f => new { f.Status, path = scanner.Redact(Path.GetRelativePath(set.TopLevel, f.FullPath)) }).ToList();
        var changes = symbols
            ? SymbolDiff.Compute(set).Select(c => new { c.Kind, name = scanner.Redact(c.Name), c.Key, c.SymbolKind, file = scanner.Redact(Path.GetRelativePath(set.TopLevel, c.FilePath)) }).ToList()
            : [];
        return Json(new { ok = true, set.BaseRef, set.MergeBase, count = files.Count, files, symbols = changes });
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Bring the index up to date with this worktree's changes against its base ref: re-reads every changed, added and untracked file, and the unsaved text of files open in an IDE. Use it after a branch switch, a rebase or a large edit outside the IDE.")]
    public string CodeRefresh(
        [Description("Full path of the .sln or .slnx file whose worktree is refreshed")] string solution)
    {
        if (!ValidSolution(solution, out var error))
            return Json(new { ok = false, error });

        var set = ChangeSetBuilder.Build(SolutionFolder(solution), BaseRefFor(solution));
        if (set.TopLevel is null)
            return Json(new { ok = true, baseRef = set.BaseRef, note = Strings.Get("CodeIndexNoBase"), refreshed = 0 });

        using var index = OpenIndexed(solution);
        var changed = set.Files.Select(f => Path.GetFullPath(f.FullPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var run = index.RefreshFromBase(solution, changed, options.Value.UseBridgeKeys ? new VsBridgeKeySource(bridge) : null);
        var buffers = SyncEditorBuffers(index, solution);
        return Json(new { ok = true, set.BaseRef, changedFiles = changed.Count, parsed = run.FilesParsed, reused = run.FilesReused, buffers, completeness = index.Query(solution, string.Empty, 0).Completeness });
    }

    /// <summary>Indexes the unsaved text open in an IDE and releases buffers that are no longer dirty. Returns the buffers indexed.</summary>
    private int SyncEditorBuffers(CodeIndex index, string solution)
    {
        if (!options.Value.UseEditorBuffers)
            return 0;

        try
        {
            return index.SyncBuffers(solution, BufferSource.GetDirty(solution), options.Value.UseBridgeKeys ? new VsBridgeKeySource(bridge) : null);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            return 0;
        }
    }

    private static string SolutionFolder(string solution) => Path.GetDirectoryName(Path.GetFullPath(solution)) ?? solution;

    /// <summary>The configured base ref for a solution: a per-repository entry that covers it, else the global one.</summary>
    private string? BaseRefFor(string solution)
    {
        var full = Path.GetFullPath(solution);
        foreach (var (repo, reference) in options.Value.BaseRefs.OrderByDescending(p => p.Key.Length))
        {
            if (IndexLocator.IsUnder(full, Path.GetFullPath(repo)))
                return reference;
        }

        return options.Value.BaseRef;
    }

    /// <summary>Opens the solution's database, registering and parsing a first batch of files when it is not complete yet.</summary>
    private CodeIndex OpenIndexed(string solution)
    {
        var index = CodeIndex.Open(IndexLocator.DatabasePath(Path.GetFullPath(solution), options.Value.IndexDirectory), options.Value.Triage());
        if (index.Query(solution, string.Empty, 0).Completeness.Layer != IndexLayer.L2)
            index.IndexSolution(solution, Math.Max(1, options.Value.FirstQueryMaxFiles), keySource: options.Value.UseBridgeKeys ? new VsBridgeKeySource(bridge) : null);

        return index;
    }

    private static bool ValidSolution(string solution, out string error)
    {
        error = string.Empty;
        var ok = !string.IsNullOrWhiteSpace(solution)
            && Path.IsPathRooted(solution)
            && (solution.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || solution.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            && File.Exists(solution);
        if (!ok)
            error = Strings.Format("CodeIndexSolutionInvalid", solution);

        return ok;
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, JsonOptions);
}
