using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Common;
using AiDevHelpers.Helpers.FileEditHelper;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Plain-text file edits confined to a workspace root, with a backup before every write.</summary>
[ToolCategory("files")]
[McpServerToolType]
internal sealed class FileEditTools(FileEditService service)
{
    /// <summary>Applies one edit in a single call. A dry run validates it first, so a failed check writes nothing.</summary>
    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description(
        "Apply a text edit in a file inside the workspace root, in one call. A dry run validates it first; a failed check writes " +
        "nothing. A .NET file is applied through the IDE. editAction:\n" +
        "  apply    - replace oldText with newText (occurrence 0 = all, N = the Nth match).\n" +
        "  insert   - insert content before or after an anchor (position 'before' or 'after', default 'after').\n" +
        "  delete   - remove pattern (isRegex=true for a regex).\n" +
        "  rename   - replace identifier oldName with newName (wholeWordOnly, replaceInComments).\n" +
        "  rollback - copy a backup (backupPath, from an earlier edit) over targetFilePath.\n" +
        "  create   - make a new file with content (never overwrites). A .NET file is added to its owning project through the preferred IDE " +
        "(.cs and similar); .sln/.slnx are made through the IDE; a project file (.csproj etc.) is refused, use project_add_plan.\n" +
        "root defaults to the git repo of the server's current folder.")]
    public async Task<string> FileEdit(
        [Description("'apply', 'insert', 'delete', 'rename' or 'rollback'")] string? editAction = null,
        [Description("File to edit, relative to root (all actions except rollback)")] string? filePath = null,
        [Description("apply: exact text to replace")] string? oldText = null,
        [Description("apply: replacement text")] string? newText = null,
        [Description("apply: 0 = all matches (default), N = the Nth")] int occurrence = 0,
        [Description("insert: anchor text")] string? anchor = null,
        [Description("insert: text to insert; create: the new file's full text")] string? content = null,
        [Description("insert: 'before' or 'after' (default 'after')")] string? position = null,
        [Description("delete: text or regex to remove")] string? pattern = null,
        [Description("delete: treat pattern as a regex")] bool isRegex = false,
        [Description("rename: identifier to replace")] string? oldName = null,
        [Description("rename: replacement identifier")] string? newName = null,
        [Description("rename: whole words only (default true)")] bool wholeWordOnly = true,
        [Description("rename: also rename on comment lines")] bool replaceInComments = false,
        [Description("Optional description of the change")] string? description = null, [Description("Required: why this call is needed, in a sentence. The person sees it before approving; a call without it is refused.")] string reason = "",
        [Description("Validate only; write nothing")] bool dryRun = false,
        [Description("rollback: backup path returned by an earlier edit")] string? backupPath = null,
        [Description("rollback: file to restore, relative to root")] string? targetFilePath = null,
        [Description("Workspace root folder (default: the git repo of the current folder)")] string? root = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(editAction))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Get("FileEditActionRequired") });
        }

        // No root and no locked repo: refuse. The server's current folder is not a trusted root.
        if (string.IsNullOrWhiteSpace(root))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Get("FileRootRequired") });
        }

        var effectiveRoot = root;

        var request = new FileEditRequest(editAction, filePath, oldText, newText, occurrence, anchor, content, position, pattern, isRegex,
            oldName, newName, wholeWordOnly, replaceInComments, description, dryRun, backupPath, targetFilePath);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var r = await service.ExecuteAsync(request, effectiveRoot, ct);
        CallTimingLog.Record($"file_edit {editAction}", System.Diagnostics.Stopwatch.GetElapsedTime(started), $"ok={r.Ok} dryRun={dryRun}");
        AiDevHelpers.Common.IdeDiagnosticLog.Record("file_edit", $"{editAction} file={filePath} root={effectiveRoot} ok={r.Ok} error={r.Error}");

        return r.Ok
            ? JsonSerializer.Serialize(new { ok = true, filePath = r.FilePath, linesChanged = r.LinesChanged, backupPath = r.BackupPath, dryRun = r.DryRun, description = r.Description })
            : JsonSerializer.Serialize(new { ok = false, error = r.Error });
    }
}
