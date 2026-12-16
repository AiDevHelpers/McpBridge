namespace AiDevHelpers.Helpers.FileEditHelper;

using AiDevHelpers.Common;

/// <summary>A planned edit. The token is single use and binds the resolved path, the root, the operation and the content hashes.</summary>
public sealed record EditPlan(string Token, string ResolvedPath, string Root, string FileSha256, string NewContentSha256, string Summary);

/// <summary>Plans a text edit without writing, then applies it only on confirm with that token.</summary>
public sealed class FileEditPlanner(FileEditEngine engine, TimeSpan? ttl = null, IIdeEditRouter? router = null)
{
    /// <summary>File types that must go through the IDE edit path. Other files keep the direct text path.</summary>
    private static readonly string[] DotNetExtensions = [".cs", ".vb", ".fs", ".csproj", ".vbproj", ".fsproj", ".props", ".targets", ".sln", ".slnx", ".resx", ".xaml"];

    /// <summary>True when the file is a .NET file whose edit must route through an IDE.</summary>
    public static bool RequiresIde(string filePath) =>
        DotNetExtensions.Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the route allows an edit; a .NET file with no single IDE route is refused.</summary>
    private bool RouteAllows(string filePath, string root) =>
        !RequiresIde(filePath) || router is null || router.Resolve(root).Status == IdeRouteStatus.Ok;

    /// <summary>Folder under the root that holds one JSON file per pending plan.</summary>
    public const string PlanFolder = ".aidevhelpers/plans";

    private readonly TimeSpan _ttl = ttl ?? TimeSpan.FromMinutes(10);

    /// <summary>Validates a replace and returns a plan, or null when the plan fails. Writes nothing to the target file.</summary>
    public async Task<EditPlan?> PlanAsync(EditOperation op, string root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root))
            return null;

        var (kind, args) = Describe(op);
        if (kind is null || !RouteAllows(op.FilePath, root))
            return null;

        var target = WorkspacePathGuard.Resolve(op.FilePath, root);
        if (!target.Ok || !File.Exists(target.FullPath))
            return null;

        // The dry run validates the edit against the current file without writing it.
        var check = await engine.ApplyAsync(op with { DryRun = true }, root, ct);
        if (!check.Ok)
            return null;

        return await StoreAsync(kind, op.FilePath, args, target.FullPath, root, ct);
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
        _ => (null, new PlanArgs()),
    };

    private async Task<EditPlan> StoreAsync(string kind, string filePath, PlanArgs args, string absPath, string root, CancellationToken ct)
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
        return new EditPlan(token, absPath, root, fileSha, newSha, $"{kind} in {filePath}");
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

        if (!RouteAllows(record.FilePath, root))
            return new EditResult(false, Strings.Get("PlanNoIdeRoute"), record.FilePath);

        var raw = await File.ReadAllBytesAsync(target.FullPath, ct);
        if (Sha256Hex(raw) != record.FileSha256)
            return new EditResult(false, Strings.Get("PlanFileChanged"), record.FilePath);

        var a = record.Args;
        return record.Kind switch
        {
            "replace" => await engine.ApplyAsync(new ReplaceOperation(record.FilePath, a.OldText!, a.NewText!, a.Occurrence), record.Root, ct),
            "insert" => await engine.ApplyAsync(new InsertOperation(record.FilePath, a.Anchor!, a.Content!, a.After), record.Root, ct),
            "delete" => await engine.ApplyAsync(new DeleteOperation(record.FilePath, a.Pattern!, a.IsRegex), record.Root, ct),
            "rename" => await engine.ApplyAsync(new RenameOperation(record.FilePath, a.OldName!, a.NewName!, a.WholeWordOnly, a.ReplaceInComments), record.Root, ct),
            "rollback" => await engine.RollbackAsync(a.BackupPath!, record.FilePath, record.Root, ct),
            _ => new EditResult(false, Strings.Get("PlanUnknownKind"), record.FilePath),
        };
    }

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
        string? BackupPath = null);
}
