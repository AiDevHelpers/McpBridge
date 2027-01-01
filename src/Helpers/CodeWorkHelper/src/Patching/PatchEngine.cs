using FE = AiDevHelpers.Helpers.FileEditHelper;
using WorkspacePathGuard = AiDevHelpers.Common.WorkspacePathGuard;
using PathCheck = AiDevHelpers.Common.PathCheck;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>
///     Applies structured, validated code edits with automatic backup + rollback.
///     Each write is atomic: validate → backup → apply → re-index.
/// </summary>
public sealed partial class PatchEngine
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Re-index after patch failed: {Msg}")]
    private static partial void LogReindexAfterPatchFailed(ILogger logger, string msg);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Op} applied to {File}: {N} lines changed")]
    private static partial void LogPatchApplied(ILogger logger, string op, string file, int n);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rolled back {File} from {Backup}")]
    private static partial void LogRolledBack(ILogger logger, string file, string backup);

    [LoggerMessage(Level = LogLevel.Error, Message = "Rollback failed for {File}")]
    private static partial void LogRollbackFailed(ILogger logger, Exception ex, string file);

    private readonly CodeWorkOptions _config;
    private readonly IFileReindexer _index;
    private readonly ILogger<PatchEngine> _logger;
    private readonly FE.FileEditEngine _engine;

    /// <param name="router">IDE route for .NET files. DI registers it, so a .NET write goes to the open IDE; null keeps the planner on disk (tests only).</param>
    /// <param name="applier">Applies a .NET write through the IDE. Paired with <paramref name="router"/>.</param>
    public PatchEngine(
        IOptions<CodeWorkOptions> config,
        IFileReindexer index,
        ILogger<PatchEngine> logger,
        FE.IIdeEditRouter? router = null,
        FE.IIdeEditApplier? applier = null,
        FE.FileTypeRouter? types = null)
    {
        _config = config.Value;
        _index = index;
        _logger = logger;
        _engine = new FE.FileEditEngine(_config.RequireAnchorMatch, _config.BackupPath);
        _planner = new FE.FileEditPlanner(_engine, router: router, applier: applier, types: types);
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public Task<PatchResult> ApplyAsync(PatchOperation op, string workspaceRoot, CancellationToken ct = default) =>
        PlanAndConfirmAsync(op, workspaceRoot, ct);

    public async Task<IReadOnlyList<PatchResult>> ApplyBatchAsync(
        IEnumerable<PatchOperation> ops, string workspaceRoot, CancellationToken ct = default)
    {
        List<PatchResult> results = [];
        foreach (PatchOperation op in ops)
        {
            ct.ThrowIfCancellationRequested();
            PatchResult r = await ApplyAsync(op, workspaceRoot, ct);
            results.Add(r);
            if (!r.Success)
            {
                break; // stop on first failure
            }
        }

        return results;
    }

    public async Task<bool> RollbackAsync(string backupPath, string targetFilePath, string workspaceRoot,
        CancellationToken ct = default)
    {
        // The source must be a backup this engine wrote and the target must be inside the workspace;
        // otherwise this would be an arbitrary file copy.
        PathCheck source = WorkspacePathGuard.Resolve(backupPath, workspaceRoot, BackupRoot(workspaceRoot));
        PathCheck dest = WorkspacePathGuard.Resolve(targetFilePath, workspaceRoot);
        if (!source.Ok || !dest.Ok || !File.Exists(source.FullPath))
        {
            return false;
        }

        backupPath = source.FullPath;
        string abs = dest.FullPath;
        try
        {
            File.Copy(backupPath, abs, true);
            _ = await _index.IndexFileAsync(workspaceRoot, targetFilePath, ct);
            LogRolledBack(_logger, targetFilePath, backupPath);
            return true;
        }
        catch (Exception ex)
        {
            LogRollbackFailed(_logger, ex, targetFilePath);
            return false;
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private string BackupRoot(string workspaceRoot)
    {
        return Path.IsPathRooted(_config.BackupPath)
            ? _config.BackupPath
            : Path.Combine(workspaceRoot, _config.BackupPath);
    }

    private static PatchResult Fail(PatchOperation op, string error, string? backupPath = null)
    {
        return new PatchResult
        {
            Success = false,
            FilePath = op.FilePath,
            Description = op.Description,
            BackupPath = backupPath,
            Error = error
        };
    }
}
