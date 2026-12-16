namespace AiDevHelpers.Helpers.FileEditHelper;

using AiDevHelpers.Common;

/// <summary>A planned edit. The token is single use and binds the resolved path, the root, the operation and the content hashes.</summary>
public sealed record EditPlan(string Token, string ResolvedPath, string Root, string FileSha256, string NewContentSha256, string Summary);

/// <summary>Plans a text edit without writing, then applies it only on confirm with that token.</summary>
public sealed class FileEditPlanner(FileEditEngine engine, TimeSpan? ttl = null)
{
    /// <summary>Folder under the root that holds one JSON file per pending plan.</summary>
    public const string PlanFolder = ".aidevhelpers/plans";

    private readonly TimeSpan _ttl = ttl ?? TimeSpan.FromMinutes(10);

    /// <summary>Validates a replace and returns a plan, or null when the plan fails. Writes nothing to the target file.</summary>
    public async Task<EditPlan?> PlanAsync(EditOperation op, string root, CancellationToken ct = default)
    {
        if (op is not ReplaceOperation replace || string.IsNullOrWhiteSpace(root))
            return null;

        var target = WorkspacePathGuard.Resolve(replace.FilePath, root);
        if (!target.Ok || !File.Exists(target.FullPath))
            return null;

        // The dry run validates the edit against the current file without writing it.
        var check = await engine.ApplyAsync(replace with { DryRun = true }, root, ct);
        if (!check.Ok)
            return null;

        var raw = await File.ReadAllBytesAsync(target.FullPath, ct);
        var fileSha = Sha256Hex(raw);
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        // The new-content hash binds the operation to the file bytes; apply is deterministic for the same bytes.
        var newSha = Sha256Hex([.. raw, .. System.Text.Encoding.UTF8.GetBytes(replace.OldText + "\u0000" + replace.NewText + "\u0000" + replace.Occurrence)]);
        var record = new PlanRecord(token, replace.FilePath, root, replace.OldText, replace.NewText, replace.Occurrence, fileSha, newSha, DateTime.UtcNow);

        var folder = Path.Combine(root, PlanFolder);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, token + ".json"), System.Text.Json.JsonSerializer.Serialize(record), ct);
        return new EditPlan(token, target.FullPath, root, fileSha, newSha, $"replace in {replace.FilePath}");
    }

    /// <summary>
    /// Applies the planned edit. The plan file is removed on any confirm attempt, so a token is single use. Refuses an unknown or
    /// expired token, and a file whose bytes changed since the plan.
    /// </summary>
    public async Task<EditResult> ConfirmAsync(string token, string root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Any(c => !Uri.IsHexDigit(c)) || string.IsNullOrWhiteSpace(root))
            return new EditResult(false, "Unknown plan token.", string.Empty);

        var path = Path.Combine(root, PlanFolder, token + ".json");
        if (!File.Exists(path))
            return new EditResult(false, "Unknown or already used plan token.", string.Empty);

        var record = System.Text.Json.JsonSerializer.Deserialize<PlanRecord>(await File.ReadAllTextAsync(path, ct));
        File.Delete(path);
        if (record is null)
            return new EditResult(false, "Unknown plan token.", string.Empty);

        if (DateTime.UtcNow - record.CreatedUtc > _ttl)
            return new EditResult(false, "Plan token expired; plan again.", record.FilePath);

        var target = WorkspacePathGuard.Resolve(record.FilePath, root);
        if (!target.Ok)
            return new EditResult(false, target.Error, record.FilePath);

        var raw = await File.ReadAllBytesAsync(target.FullPath, ct);
        if (Sha256Hex(raw) != record.FileSha256)
            return new EditResult(false, "The file changed after the plan; plan again.", record.FilePath);

        return await engine.ApplyAsync(new ReplaceOperation(record.FilePath, record.OldText, record.NewText, record.Occurrence), record.Root, ct);
    }

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>What a pending plan stores on disk, so confirm can apply it from the token alone.</summary>
    private sealed record PlanRecord(string Token, string FilePath, string Root, string OldText, string NewText, int Occurrence,
        string FileSha256, string NewContentSha256, DateTime CreatedUtc);
}
