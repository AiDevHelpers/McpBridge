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
        return new PatchResult
        {
            Success = r.Ok,
            FilePath = r.FilePath,
            LinesChanged = r.LinesChanged,
            BackupPath = r.BackupPath,
            Error = r.Error,
            WasDryRun = false,
            Description = r.Description ?? string.Empty,
        };
    }

    private FE.EditOperation? ToFileEdit(PatchOperation op) => op switch
    {
        ReplaceOperation r => new FE.ReplaceOperation(r.FilePath, r.OldText, r.NewText, r.Occurrence, r.Description),
        InsertOperation i => new FE.InsertOperation(i.FilePath, i.Anchor, i.Content, i.Position == InsertPosition.After, i.Description),
        DeleteOperation d => new FE.DeleteOperation(d.FilePath, d.Pattern, d.IsRegex, d.Description),
        RenameOperation n => new FE.RenameOperation(n.FilePath, n.OldName, n.NewName, Description: n.Description),
        _ => null,
    };
}
