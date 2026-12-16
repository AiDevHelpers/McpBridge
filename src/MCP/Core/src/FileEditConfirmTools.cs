using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Common;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Applies a token from file_edit. Low: the planner only plans paths inside the workspace root, so a confirm writes inside the
/// working folder. A path outside it never gets a token.
/// </summary>
[ToolCategory("files")]
[McpServerToolType]
internal sealed class FileEditConfirmTools
{
    [McpServerTool]
    [DangerousTool(DangerLevel.Low)]
    [Description(
        "Apply a planned text edit by its token from file_edit. The token is single use and expires after 10 minutes. Refused when the " +
        "token is unknown or used, expired, or the file changed since the plan. A .NET file is applied in the IDE. root defaults to " +
        "the git repo of the server's current folder.")]
    public static async Task<string> FileEditConfirm(
        [Description("The token returned by file_edit")] string token,
        [Description("Required: why this write is needed, in a sentence. The person sees it before approving; a call without it is refused.")] string reason = "",
        [Description("Workspace root folder (default: the git repo of the current folder)")] string? root = null,
        CancellationToken ct = default)
    {
        var effectiveRoot = string.IsNullOrWhiteSpace(root)
            ? RepoSettingsFile.FindRepoRootFromFolder(Directory.GetCurrentDirectory())
            : root;

        var r = await FileEditTools.Service.ConfirmAsync(token, effectiveRoot ?? string.Empty, ct);

        return r.Ok
            ? JsonSerializer.Serialize(new { ok = true, filePath = r.FilePath, linesChanged = r.LinesChanged, backupPath = r.BackupPath, description = r.Description })
            : JsonSerializer.Serialize(new { ok = false, error = r.Error });
    }
}
