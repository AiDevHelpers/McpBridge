using FE = AiDevHelpers.Helpers.FileEditHelper;

namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>Result of a plan: a single-use token on success, or the reason the plan was refused.</summary>
public sealed record PatchPlanResult(string? Token, string? Error, string Description);

/// <summary>Plan-then-confirm entry points. Writes go through the shared FileEditHelper planner.</summary>
public sealed partial class PatchEngine
{
    private readonly FE.FileEditPlanner _planner;

    /// <summary>Validates a patch and returns a token. Writes nothing to the file.</summary>
    public async Task<PatchPlanResult> PlanAsync(PatchOperation op, string workspaceRoot, CancellationToken ct = default)
    {
        FE.EditOperation? mapped = ToFileEdit(op);
        if (mapped is null)
        {
            return new PatchPlanResult(null, Strings.Format("UnknownOperationType", op.GetType().Name), op.Description);
        }

        FE.EditPlan? plan = await _planner.PlanAsync(mapped, workspaceRoot, ct);
        return plan is null
            ? new PatchPlanResult(null, Strings.Get("PlanFailed"), op.Description)
            : new PatchPlanResult(plan.Token, null, op.Description);
    }

    /// <summary>Plans and then confirms one patch in-process, for callers that run a whole step (the plan executor). A refused plan writes nothing.</summary>
    public async Task<PatchResult> PlanAndConfirmAsync(PatchOperation op, string workspaceRoot, CancellationToken ct = default)
    {
        PatchPlanResult planned = await PlanAsync(op, workspaceRoot, ct);
        if (planned.Token is null)
        {
            return new PatchResult { Success = false, FilePath = op.FilePath, Description = op.Description, Error = planned.Error };
        }

        return await ConfirmAsync(planned.Token, workspaceRoot, ct);
    }

    /// <summary>Applies a planned patch. The token is single use and refused if the file changed after the plan.</summary>
    public async Task<PatchResult> ConfirmAsync(string token, string workspaceRoot, CancellationToken ct = default)
    {
        FE.EditResult r = await _planner.ConfirmAsync(token, workspaceRoot, ct);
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
