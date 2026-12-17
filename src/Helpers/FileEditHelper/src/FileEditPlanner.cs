namespace AiDevHelpers.Helpers.FileEditHelper;

using AiDevHelpers.Common;

/// <summary>A planned edit. The token is single use and binds the resolved path, the root, the operation and the content hashes.</summary>
public sealed record EditPlan(string Token, string ResolvedPath, string Root, string FileSha256, string NewContentSha256, string Summary);

/// <summary>Plans a text edit without writing, then applies it only on confirm with that token.</summary>
public sealed class FileEditPlanner(FileEditEngine engine, TimeSpan? ttl = null, IIdeEditRouter? router = null, IIdeEditApplier? applier = null)
{
    /// <summary>File types that must go through the IDE edit path. Other files keep the direct text path.</summary>
    private static readonly string[] DotNetExtensions = [".cs", ".vb", ".fs", ".csproj", ".vbproj", ".fsproj", ".props", ".targets", ".sln", ".slnx", ".resx", ".xaml"];

    /// <summary>True when the file is a .NET file whose edit must route through an IDE.</summary>
    public static bool RequiresIde(string filePath) =>
        DotNetExtensions.Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a plan may proceed for this file, and the IDE state to report. A .NET file needs one open IDE, or a known solution
    /// whose preferred IDE starts at confirm. Ambiguous and unknown routes are refused. Text files need no route.
    /// </summary>
    private bool RouteAllows(string filePath, string root, out string ideState)
    {
        ideState = string.Empty;
        if (!RequiresIde(filePath) || router is null)
            return true;

        var route = router.Resolve(root);
        if (route.Status == IdeRouteStatus.Ok)
        {
            ideState = Strings.Format("PlanIdeOpen", route.SolutionPath);
            return true;
        }

        if (route.Status == IdeRouteStatus.NoInstance && route.SolutionPath is not null)
        {
            ideState = Strings.Format("PlanIdeLaunchAtConfirm", route.SolutionPath);
            return true;
        }

        return false;
    }

    /// <summary>Folder under the root that holds one JSON file per pending plan.</summary>
    public const string PlanFolder = ".aidevhelpers/plans";

    private readonly TimeSpan _ttl = ttl ?? TimeSpan.FromMinutes(10);

    /// <summary>Validates a replace and returns a plan, or null when the plan fails. Writes nothing to the target file.</summary>
    public async Task<EditPlan?> PlanAsync(EditOperation op, string root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root))
            return null;

        var (kind, args) = Describe(op);
        if (kind is null || !RouteAllows(op.FilePath, root, out var ideState))
            return null;

        var target = WorkspacePathGuard.Resolve(op.FilePath, root);
        if (!target.Ok || !File.Exists(target.FullPath))
            return null;

        // The dry run validates the edit against the current file without writing it.
        var check = await engine.ApplyAsync(op with { DryRun = true }, root, ct);
        if (!check.Ok)
            return null;

        return await StoreAsync(kind, op.FilePath, args, target.FullPath, root, ct, ideState);
    }

    /// <summary>Plans a rollback of <paramref name="targetFile" /> to <paramref name="backupPath" />, the backup an earlier edit wrote.</summary>
    public async Task<EditPlan?> PlanRollbackAsync(string backupPath, string targetFile, string root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(backupPath))
            return null;

        var target = WorkspacePathGuard.Resolve(targetFile, root);
        if (!target.Ok || !File.Exists(target.FullPath))
            return null;

        return await StoreAsync("rollback", targetFile, new PlanArgs(BackupPath: backupPath), target.FullPath, root, ct);
    }

    private static (string? Kind, PlanArgs Args) Describe(EditOperation op) => op switch
    {
        ReplaceOperation r => ("replace", new PlanArgs(OldText: r.OldText, NewText: r.NewText, Occurrence: r.Occurrence)),
        InsertOperation i => ("insert", new PlanArgs(Anchor: i.Anchor, Content: i.Content, After: i.After)),
        DeleteOperation d => ("delete", new PlanArgs(Pattern: d.Pattern, IsRegex: d.IsRegex)),
        RenameOperation n => ("rename", new PlanArgs(OldName: n.OldName, NewName: n.NewName, WholeWordOnly: n.WholeWordOnly, ReplaceInComments: n.ReplaceInComments)),
        EditBatchOperation b when b.Edits.All(e => e is not EditBatchOperation && Describe(e).Kind is not null) =>
            ("batch", new PlanArgs(Steps: b.Edits.Select(e => new PlanStep(Describe(e).Kind!, Describe(e).Args)).ToList())),
        _ => (null, new PlanArgs()),
    };

    private async Task<EditPlan> StoreAsync(string kind, string filePath, PlanArgs args, string absPath, string root, CancellationToken ct, string ideState = "")
    {
        var raw = await File.ReadAllBytesAsync(absPath, ct);
        var fileSha = Sha256Hex(raw);
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        // The new-content hash binds the kind and arguments to the file bytes; each apply is deterministic for the same bytes.
        var newSha = Sha256Hex([.. raw, .. System.Text.Encoding.UTF8.GetBytes(kind + "\u0000" + System.Text.Json.JsonSerializer.Serialize(args))]);
        var record = new PlanRecord(token, kind, filePath, root, args, fileSha, newSha, DateTime.UtcNow);

        var folder = Path.Combine(root, PlanFolder);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, token + ".json"), System.Text.Json.JsonSerializer.Serialize(record), ct);
        var summary = $"{kind} in {filePath}" + (ideState.Length > 0 ? " " + ideState : string.Empty);
        return new EditPlan(token, absPath, root, fileSha, newSha, summary);
    }

    /// <summary>
    /// Applies the planned edit. The plan file is removed on any confirm attempt, so a token is single use. Refuses an unknown or
    /// expired token, and a file whose bytes changed since the plan.
    /// </summary>
    public async Task<EditResult> ConfirmAsync(string token, string root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Any(c => !Uri.IsHexDigit(c)) || string.IsNullOrWhiteSpace(root))
            return new EditResult(false, Strings.Get("PlanTokenUnknown"), string.Empty);

        var path = Path.Combine(root, PlanFolder, token + ".json");
        if (!File.Exists(path))
            return new EditResult(false, Strings.Get("PlanTokenUnknownOrUsed"), string.Empty);

        var record = System.Text.Json.JsonSerializer.Deserialize<PlanRecord>(await File.ReadAllTextAsync(path, ct));
        File.Delete(path);
        if (record is null)
            return new EditResult(false, Strings.Get("PlanTokenUnknown"), string.Empty);

        if (DateTime.UtcNow - record.CreatedUtc > _ttl)
            return new EditResult(false, Strings.Get("PlanTokenExpired"), record.FilePath);

        var target = WorkspacePathGuard.Resolve(record.FilePath, root);
        if (!target.Ok)
            return new EditResult(false, target.Error, record.FilePath);

        var raw = await File.ReadAllBytesAsync(target.FullPath, ct);
        if (Sha256Hex(raw) != record.FileSha256)
            return new EditResult(false, Strings.Get("PlanFileChanged"), record.FilePath);

        if (router is not null && RequiresIde(record.FilePath))
            return await ApplyThroughIdeAsync(record, ct);

        var a = record.Args;
        return record.Kind switch
        {
            "replace" => await engine.ApplyAsync(new ReplaceOperation(record.FilePath, a.OldText!, a.NewText!, a.Occurrence), record.Root, ct),
            "insert" => await engine.ApplyAsync(new InsertOperation(record.FilePath, a.Anchor!, a.Content!, a.After), record.Root, ct),
            "delete" => await engine.ApplyAsync(new DeleteOperation(record.FilePath, a.Pattern!, a.IsRegex), record.Root, ct),
            "rename" => await engine.ApplyAsync(new RenameOperation(record.FilePath, a.OldName!, a.NewName!, a.WholeWordOnly, a.ReplaceInComments), record.Root, ct),
            "rollback" => await engine.RollbackAsync(a.BackupPath!, record.FilePath, record.Root, ct),
            "batch" => await engine.ApplyAsync(new EditBatchOperation(record.FilePath, a.Steps!.Select(s => OperationOf(record.FilePath, s.Kind, s.Args)!).ToList()), record.Root, ct),
            _ => new EditResult(false, Strings.Get("PlanUnknownKind"), record.FilePath),
        };
    }

    /// <summary>
    /// Confirm for a .NET file with a router: the edit runs in the IDE, never on the disk. A closed IDE is launched first, and only
    /// here, so a plan never starts one. Rename and rollback are not routed to the IDE yet and are refused.
    /// </summary>
    private async Task<EditResult> ApplyThroughIdeAsync(PlanRecord record, CancellationToken ct)
    {
        if (applier is null)
            return new EditResult(false, Strings.Get("PlanNoIdeApplier"), record.FilePath);

        var op = IdeOperation(record);
        if (op is null)
            return new EditResult(false, Strings.Format("PlanIdeKindUnsupported", record.Kind), record.FilePath);

        var route = router!.Resolve(record.Root);
        if (route.Status == IdeRouteStatus.NoInstance && route.SolutionPath is { } solution)
        {
            var launchError = await applier.LaunchAsync(solution, ct);
            if (launchError is not null)
                return new EditResult(false, launchError, record.FilePath);

            route = router.Resolve(record.Root);
        }

        if (route.Status != IdeRouteStatus.Ok || route.SolutionPath is null)
            return new EditResult(false, Strings.Get("PlanNoIdeRoute"), record.FilePath);

        var outcome = await applier.ApplyAsync(op, record.Root, route.SolutionPath, ct);
        if (outcome.Ok || await FileUnchangedAsync(record, ct))
            return outcome;

        // The IDE failed but the file changed on disk: the write may have landed, so say the outcome is unknown.
        return new EditResult(false, Strings.Format("IdeOutcomeUnknown", outcome.Error ?? string.Empty), record.FilePath);
    }

    /// <summary>True when the file still has the bytes the plan was made from.</summary>
    private async Task<bool> FileUnchangedAsync(PlanRecord record, CancellationToken ct)
    {
        var target = WorkspacePathGuard.Resolve(record.FilePath, record.Root);
        return !target.Ok || Sha256Hex(await File.ReadAllBytesAsync(target.FullPath, ct)) == record.FileSha256;
    }

    /// <summary>The stored plan as an engine operation for the IDE path. Null for kinds the IDE path does not route yet.</summary>
    private static EditOperation? IdeOperation(PlanRecord record)
    {
        if (record.Kind == "batch")
        {
            var ops = record.Args.Steps!.Select(s => IdeStep(record.FilePath, s.Kind, s.Args)).ToList();
            return ops.Contains(null) ? null : new EditBatchOperation(record.FilePath, ops!);
        }

        return IdeStep(record.FilePath, record.Kind, record.Args);
    }

    /// <summary>One step for the IDE path. Rename, rollback and regex delete are not routed to the IDE yet.</summary>
    private static EditOperation? IdeStep(string filePath, string kind, PlanArgs a) =>
        kind is "rename" or "rollback" || (kind == "delete" && a.IsRegex) ? null : OperationOf(filePath, kind, a);

    /// <summary>The engine operation for one stored step. Null for rollback, which has no operation.</summary>
    private static EditOperation? OperationOf(string filePath, string kind, PlanArgs a) => kind switch
    {
        "replace" => new ReplaceOperation(filePath, a.OldText!, a.NewText!, a.Occurrence),
        "insert" => new InsertOperation(filePath, a.Anchor!, a.Content!, a.After),
        "delete" => new DeleteOperation(filePath, a.Pattern!, a.IsRegex),
        "rename" => new RenameOperation(filePath, a.OldName!, a.NewName!, a.WholeWordOnly, a.ReplaceInComments),
        _ => null,
    };

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>What a pending plan stores on disk, so confirm can apply it from the token alone.</summary>
    private sealed record PlanRecord(string Token, string Kind, string FilePath, string Root, PlanArgs Args,
        string FileSha256, string NewContentSha256, DateTime CreatedUtc);

    /// <summary>The arguments of each operation kind. Only the fields of the stored kind are set.</summary>
    private sealed record PlanArgs(
        string? OldText = null, string? NewText = null, int Occurrence = 0,
        string? Anchor = null, string? Content = null, bool After = true,
        string? Pattern = null, bool IsRegex = false,
        string? OldName = null, string? NewName = null, bool WholeWordOnly = true, bool ReplaceInComments = false,
        string? BackupPath = null, IReadOnlyList<PlanStep>? Steps = null);

    /// <summary>One edit of a batch: its kind and arguments.</summary>
    private sealed record PlanStep(string Kind, PlanArgs Args);
}
