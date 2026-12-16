namespace AiDevHelpers.Helpers.FileEditHelper;

/// <summary>A planned edit. The token is single use and binds the resolved path, the root, the operation and the content hashes.</summary>
public sealed record EditPlan(string Token, string ResolvedPath, string Root, string FileSha256, string NewContentSha256, string Summary);

/// <summary>Plans a text edit without writing, then applies it only on confirm with that token.</summary>
public sealed class FileEditPlanner(FileEditEngine engine)
{
    /// <summary>Validates the operation and returns a plan, or null when the plan fails. Writes nothing.</summary>
    public Task<EditPlan?> PlanAsync(EditOperation op, string root, CancellationToken ct = default) =>
        throw new NotImplementedException("unit 3");

    /// <summary>Applies the planned edit. Refuses an unknown, reused or expired token, and a file that changed since the plan.</summary>
    public Task<EditResult> ConfirmAsync(string token, string root, CancellationToken ct = default) =>
        throw new NotImplementedException("unit 3");
}
