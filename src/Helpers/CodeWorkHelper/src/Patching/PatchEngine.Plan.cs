using FE = AiDevHelpers.Helpers.FileEditHelper;

namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>One-step patch entry point. Writes go through the shared FileEditHelper planner.</summary>
public sealed partial class PatchEngine
{
    private readonly FE.FileEditPlanner _planner;

    /// <summary>Validates and applies one patch in a single call, for callers that run a whole step (the plan executor). A failed check writes nothing.</summary>
    public async Task<PatchResult> PlanAndConfirmAsync(PatchOperation op, string workspaceRoot, CancellationToken ct = default)
    {
        FE.EditOperation? mapped = ToFileEdit(op);
        if (mapped is null)
        {
            return new PatchResult { Success = false, FilePath = op.FilePath, Description = op.Description, Error = Strings.Format("UnknownOperationType", op.GetType().Name) };
        }

        FE.EditResult r = await _planner.ApplyAsync(mapped, workspaceRoot, ct);
        if (r.Ok && !r.DryRun)
        {
            try
            {
                _ = await _index.IndexFileAsync(workspaceRoot, op.FilePath, ct);
            }
            catch (Exception ex)
            {
                LogReindexAfterPatchFailed(_logger, ex.Message);
            }

            LogPatchApplied(_logger, op.GetType().Name, op.FilePath, r.LinesChanged);
        }

        return new PatchResult
        {
            Success = r.Ok,
            FilePath = r.FilePath,
            LinesChanged = r.LinesChanged,
            BackupPath = r.BackupPath,
            Error = r.Error,
            WasDryRun = r.DryRun,
            Description = r.Description ?? string.Empty,
        };
    }

    private FE.EditOperation? ToFileEdit(PatchOperation op) => op switch
    {
        ReplaceOperation r => new FE.ReplaceOperation(r.FilePath, r.OldText, r.NewText, r.Occurrence, r.Description, r.DryRun),
        InsertOperation i => new FE.InsertOperation(i.FilePath, i.Anchor, i.Content, i.Position == InsertPosition.After, i.Description, i.DryRun),
        DeleteOperation d => new FE.DeleteOperation(d.FilePath, d.Pattern, d.IsRegex, d.Description, d.DryRun),
        RenameOperation n => new FE.RenameOperation(n.FilePath, n.OldName, n.NewName, n.WholeWordOnly, n.ReplaceInComments, n.Description, n.DryRun),
        _ => null,
    };
}
