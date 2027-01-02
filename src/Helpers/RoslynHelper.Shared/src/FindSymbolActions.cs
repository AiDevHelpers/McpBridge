using System.Security.Cryptography;
using AiDevHelpers.IdeHelpers.Engines;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;

namespace AiDevHelpers.Helpers.RoslynHelper;

/// <summary>
/// findSymbol: locates declarations in one file of the loaded solution. The reply carries the SHA-256 of the file's bytes
/// on disk, so a caller can check that the positions describe the file it will edit. See conformance/protocol.md.
/// </summary>
public static class FindSymbolActions
{
    public static void Register(ActionDispatcher dispatcher, Func<Solution?> current) =>
        dispatcher.Register("findSymbol", args => FindAsync(args, current));

    private static async Task<object> FindAsync(JToken args, Func<Solution?> current)
    {
        var solution = current() ?? throw new InvalidOperationException(Strings.Get("NoSolutionLoaded"));
        var file = ArgumentParsers.RequireString(args, "file");
        var name = ArgumentParsers.RequireString(args, "name");
        var line = ArgumentParsers.OptionalInt(args, "line");
        var column = ArgumentParsers.OptionalInt(args, "column");
        var kind = ArgumentParsers.OptionalString(args, "kind");
        var containingType = ArgumentParsers.OptionalString(args, "containingType");

        var documentId = solution.GetDocumentIdsWithFilePath(file).FirstOrDefault();
        if (documentId is null)
        {
            return new { status = "fileNotInSolution", capability = "findSymbol/1", hash = (string?)null, declarations = Array.Empty<object>() };
        }

        // Every document of the solution must still match disk; a changed one makes the positions unsafe to edit against.
        foreach (var project in solution.Projects)
        {
            foreach (var other in project.Documents)
            {
                if (other.FilePath is not { } path || !File.Exists(path))
                {
                    continue;
                }

                var diskText = FindSymbolReply.Decode(await File.ReadAllBytesAsync(path).ConfigureAwait(false));
                var workspaceText = (await other.GetTextAsync().ConfigureAwait(false)).ToString();
                if (!string.Equals(diskText, workspaceText, StringComparison.Ordinal))
                {
                    return new { status = "stale", capability = "findSymbol/1", hash = (string?)null, declarations = Array.Empty<object>(), file = path };
                }
            }
        }

        var document = solution.GetDocument(documentId)!;
        var text = await document.GetTextAsync().ConfigureAwait(false);
        using var timeout = new CancellationTokenSource(FindSymbolReply.DefaultTimeout);
        var result = FindSymbolEngine.Find(text.ToString(), name, line, column, kind, containingType, timeout.Token);

        var bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        return new
        {
            status = StatusName(result.Status),
            capability = "findSymbol/1",
            hash,
            declarations = result.Declarations.Select(d => new
            {
                kind = d.Kind,
                containingType = d.ContainingType,
                name = d.Name,
                line = d.Line,
                column = d.Column,
                startLine = d.StartLine,
                startColumn = d.StartColumn,
                endLine = d.EndLine,
                endColumn = d.EndColumn,
            }).ToArray(),
        };
    }

    private static string StatusName(FindSymbolStatus status) => status switch
    {
        FindSymbolStatus.Found => "found",
        FindSymbolStatus.NotFound => "notFound",
        FindSymbolStatus.NoMatch => "noMatch",
        FindSymbolStatus.Ambiguous => "ambiguous",
        FindSymbolStatus.FileNotInSolution => "fileNotInSolution",
        FindSymbolStatus.LoadFailed => "loadFailed",
        _ => status.ToString(),
    };
}
