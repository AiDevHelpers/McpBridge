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
[McpServerToolType]
internal sealed class CodeIndexTools(IOptions<CodeIndexOptions> options)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    [McpServerTool]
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
        var pack = CodeContextBuilder.Build(index, solution, query, budget);
        return Json(new { ok = true, pack.Completeness, pack.BudgetTokens, pack.UsedTokens, pack.Truncated, count = pack.Entries.Count, entries = pack.Entries });
    }

    [McpServerTool]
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
        var detail = CodeContextBuilder.GetSymbol(index, solution, id.Trim());
        return detail is null
            ? Json(new { ok = false, error = Strings.Format("CodeIndexSymbolNotFound", id), completeness = index.Query(solution, string.Empty, 0).Completeness })
            : Json(new { ok = true, detail.Symbol, detail.Members, detail.Completeness });
    }

    /// <summary>Opens the solution's database, registering and parsing a first batch of files when it is not complete yet.</summary>
    private CodeIndex OpenIndexed(string solution)
    {
        var index = CodeIndex.Open(IndexLocator.DatabasePath(Path.GetFullPath(solution), options.Value.IndexDirectory, options.Value.Roots.Select(Path.GetFullPath).ToList()));
        if (index.Query(solution, string.Empty, 0).Completeness.Layer != IndexLayer.L1)
            index.IndexSolution(solution, Math.Max(1, options.Value.FirstQueryMaxFiles));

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
