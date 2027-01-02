using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Helpers.FileEditHelper;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Reads a text file inside a workspace root: whole-file sha256 and a numbered line range.</summary>
[ToolCategory("files")]
[McpServerToolType]
internal sealed class FileReadTools(FileTypeRouter router)
{
    /// <summary>Reads a text file (or a line range of it). Nothing is written.</summary>
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description(
        "Read a text file inside the workspace root. Returns encoding, bytes, sha256 of the whole file, lineEndings (LF, CRLF, mixed, none), " +
        "lineCount, and numbered lines for startLine..endLine (both optional, 1-based). Undecodable files are refused. Reads at most 2000 " +
        "lines per call: when truncated is true, ask again from nextLine. root is required: pass the repo folder.")]
    public string FileRead(
        [Description("File to read, absolute or relative to root")] string? filePath = null,
        [Description("Workspace root folder (required unless the session has a locked repo)")] string? root = null,
        [Description("First line to return, 1-based (default 1)")] int? startLine = null,
        [Description("Last line to return, inclusive (default the last line)")] int? endLine = null,
        [Description("Required: why this call is needed, in a sentence.")] string reason = "",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Get("FileRootRequired") });
        }

        // The path guard runs first; a helper that claims the file's type serves the read, otherwise the text reader does.
        var check = AiDevHelpers.Common.WorkspacePathGuard.Resolve(filePath, root);
        if (!check.Ok)
        {
            return JsonSerializer.Serialize(new { ok = false, error = check.Error });
        }

        var r = router.Read(check.FullPath!, startLine, endLine) ?? FileTextReader.Read(filePath, root, startLine, endLine);
        if (!r.Ok)
        {
            return JsonSerializer.Serialize(new { ok = false, error = r.Error });
        }

        return JsonSerializer.Serialize(new
        {
            ok = true,
            path = r.FullPath,
            encoding = r.Encoding,
            bytes = r.Bytes,
            sha256 = r.Sha256,
            lineEndings = r.LineEndings,
            lineCount = r.LineCount,
            range = r.StartLine is null ? null : new { startLine = r.StartLine, endLine = r.EndLine },
            lines = r.Lines!.Select(l => new { n = l.N, text = l.Text }),
            truncated = r.Truncated,
            nextLine = r.NextLine,
        });
    }
}
