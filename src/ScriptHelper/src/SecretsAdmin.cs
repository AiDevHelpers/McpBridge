using System.Text.Json;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>Where the secrets files live under the script-helper data root, which only administrators can write and users can read.</summary>
public sealed record SecretsPaths(string Vault, string Approvals, string Index, string AuditLog)
{
    public static SecretsPaths Under(string dataRoot) => new(
        Path.Combine(dataRoot, "vault"),
        Path.Combine(dataRoot, "secret-approvals"),
        Path.Combine(dataRoot, "secrets-index.json"),
        Path.Combine(dataRoot, "audit.log"));
}

/// <summary>A registered project whose manifest may hold secret uses.</summary>
public sealed record SecretsProject(string Id, string Root);

public sealed record SecretsIndexSecret(string Name, bool Passphrase);

public sealed record SecretsIndexUse(
    string ProjectId, string ProjectRoot, string Secret, string Executable, IReadOnlyList<string> Args, IReadOnlyList<string> Hosts,
    string Delivery, string EntryHash, bool Approved);

/// <summary>
/// What the tray may show, since it cannot read the vault folder: names, the protection mode, each manifest use and whether it is
/// approved, and the last audit lines. It never holds a value or a passphrase.
/// </summary>
public sealed record SecretsIndex(
    ProtectionMode Mode, DateTime WrittenUtc, IReadOnlyList<SecretsIndexSecret> Secrets, IReadOnlyList<SecretsIndexUse> Uses,
    IReadOnlyList<string> Problems, IReadOnlyList<string> Audit)
{
    private const long MaxBytes = 2 * 1024 * 1024;

    /// <summary>The index, or null when it is missing or unreadable.</summary>
    public static SecretsIndex? Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return stream.Length > MaxBytes ? null : JsonSerializer.Deserialize<SecretsIndex>(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// The vault and approval changes an administrator makes. Runs only in an elevated process. Every change is audited by name and
/// rewrites the index.
/// </summary>
public sealed class SecretsAdmin(
    SecretVault vault, SecretsPaths paths, Func<IReadOnlyList<SecretsProject>> projects, IApprovalSigner signer, VersionCounter versions,
    IExecutablePinner pinner, Action<string> audit, Func<DateTime>? now = null)
{
    private const int AuditTail = 50;
    private const string AuditMark = " secret-";

    /// <summary>Adds a secret, or replaces it (rotation).</summary>
    public void Put(string name, string value, string? passphrase = null)
    {
        vault.Put(name, value, passphrase);
        Changed($"put secret={name}{(passphrase is null ? string.Empty : " passphrase")}");
    }

    public bool Remove(string name)
    {
        if (!vault.Remove(name))
            return false;

        Changed($"remove secret={name}");
        return true;
    }

    /// <summary>
    /// Approves the manifest entry whose hash is <paramref name="entryHash"/>, the one the person was shown. An entry that changed
    /// since then has another hash, so it is refused.
    /// </summary>
    public Decision Approve(string projectId, string entryHash, string executablePath)
    {
        if (Find(projectId, entryHash) is not var (project, manifest, entry))
            return new Decision(false, "the manifest no longer holds this entry; refresh and look again");

        if (!string.Equals(Path.GetFileName(executablePath), entry.Executable, StringComparison.OrdinalIgnoreCase))
            return new Decision(false, $"the program must be {entry.Executable}");

        var result = Authorizer(manifest).Approve(entry, executablePath, project.Id, project.Root);
        if (result.Allowed)
            Changed($"approve secret={entry.Secret} exe={entry.Executable} entry={entryHash[..16]}");

        return result;
    }

    public Decision Revoke(string projectId, string entryHash)
    {
        if (Find(projectId, entryHash) is not var (project, manifest, entry))
            return new Decision(false, "the manifest no longer holds this entry; refresh and look again");

        Authorizer(manifest).Revoke(entry, project.Id);
        Changed($"revoke secret={entry.Secret} exe={entry.Executable} entry={entryHash[..16]}");
        return new Decision(true, "revoked");
    }

    public byte[] Export(string passphrase)
    {
        var blob = vault.Export(passphrase);
        Changed("export");
        return blob;
    }

    public int Restore(byte[] blob, string passphrase)
    {
        var count = vault.Import(blob, passphrase);
        Changed($"restore count={count}");
        return count;
    }

    public SecretsIndex WriteIndex()
    {
        var secrets = vault.Names().Select(n => new SecretsIndexSecret(n, vault.RequiresPassphrase(n))).ToList();
        var uses = new List<SecretsIndexUse>();
        var problems = new List<string>();
        foreach (var project in projects())
        {
            var loaded = SecretManifestLoader.Load(project.Root);
            problems.AddRange(loaded.Errors.Select(e => $"{project.Root}: {e}"));
            foreach (var entry in loaded.Manifest?.Entries ?? [])
            {
                var hash = entry.Hash();
                var approved = SecretApprovalStore.IsApproved(paths.Approvals, signer, versions, project.Id, project.Root, hash);
                uses.Add(new SecretsIndexUse(project.Id, project.Root, entry.Secret, entry.Executable, entry.Args, entry.Hosts, entry.Delivery, hash, approved));
            }
        }

        var index = new SecretsIndex(vault.Mode, (now ?? (() => DateTime.UtcNow))(), secrets, uses, problems, Tail());
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Index)!);
        var temporary = paths.Index + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(index));
        File.Move(temporary, paths.Index, overwrite: true);
        return index;
    }

    private void Changed(string what)
    {
        audit("secret-admin " + what);
        WriteIndex();
    }

    private SecretUseAuthorizer Authorizer(SecretManifest manifest) => new(manifest, paths.Approvals, signer, versions, pinner);

    private (SecretsProject, SecretManifest, SecretUseEntry)? Find(string projectId, string entryHash)
    {
        var project = projects().FirstOrDefault(p => p.Id == projectId);
        if (project is null || SecretManifestLoader.Load(project.Root).Manifest is not { } manifest)
            return null;

        var entry = manifest.Entries.FirstOrDefault(e => e.Hash() == entryHash);
        return entry is null ? null : (project, manifest, entry);
    }

    private List<string> Tail()
    {
        try
        {
            return File.ReadLines(paths.AuditLog).Where(l => l.Contains(AuditMark, StringComparison.Ordinal)).TakeLast(AuditTail).ToList();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
    }
}
