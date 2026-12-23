using System.Text;
using System.Text.Json;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// An administrator's approval of one manifest entry. It binds the project, the checkout root, a version (replay), the hash of the entry
/// (secret, executable, arguments, hosts, delivery) and the executable's pin, so changing any of them, copying the file to another
/// checkout or restoring a revoked one is refused. It holds names and hashes, never a secret value.
/// </summary>
public sealed record SecretApproval(string ProjectId, string ProjectRoot, long Version, string EntryHash, string ExecutablePin, string Signature);

/// <summary>The signed secret-use approvals, kept in the admin-only data root, one file per entry, never in the repo.</summary>
public static class SecretApprovalStore
{
    private const string PayloadTag = "ScriptHelper.SecretUse.v1";
    private const long MaxBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The replay counter key: one per entry, so approving or revoking one entry never touches another.</summary>
    public static string VersionKey(string projectId, string entryHash) => projectId + "-su-" + entryHash[..16];

    public static string PathFor(string directory, string projectId, string entryHash)
    {
        var safe = new string(projectId.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
        return Path.Combine(directory, safe + "-" + entryHash[..32] + ".json");
    }

    /// <summary>Signs and writes an approval at the next version, then moves the replay counter to it.</summary>
    public static void Approve(string directory, string projectId, string projectRoot, string entryHash, string executablePin, IApprovalSigner signer, VersionCounter versions)
    {
        var key = VersionKey(projectId, entryHash);
        var unsigned = new SecretApproval(projectId, NormalizeRoot(projectRoot), versions.Get(key) + 1, entryHash, executablePin, string.Empty);
        var signed = unsigned with { Signature = signer.Sign(Payload(unsigned)) };

        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetRandomFileName());
        File.WriteAllText(temp, JsonSerializer.Serialize(signed, Options));
        File.Move(temp, PathFor(directory, projectId, entryHash), overwrite: true);
        versions.Bump(key, signed.Version);
    }

    /// <summary>Deletes the approval and moves the counter past it, so a restored copy of the file is a replay.</summary>
    public static void Revoke(string directory, string projectId, string entryHash, VersionCounter versions)
    {
        var path = PathFor(directory, projectId, entryHash);
        if (File.Exists(path))
            File.Delete(path);

        var key = VersionKey(projectId, entryHash);
        versions.Bump(key, versions.Get(key) + 1);
    }

    /// <summary>True when the entry has a signed, current approval for this project and checkout. The executable is not looked at.</summary>
    public static bool IsApproved(string directory, IApprovalSigner signer, VersionCounter versions, string projectId, string projectRoot, string entryHash)
    {
        try
        {
            var info = new FileInfo(PathFor(directory, projectId, entryHash));
            if (!info.Exists || info.Length > MaxBytes)
                return false;

            var pin = JsonSerializer.Deserialize<SecretApproval>(File.ReadAllBytes(info.FullName))?.ExecutablePin;
            return pin is not null && Check(directory, signer, versions, projectId, projectRoot, entryHash, pin).Allowed;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static Decision Check(string directory, IApprovalSigner signer, VersionCounter versions, string projectId, string projectRoot, string entryHash, string currentPin)
    {
        SecretApproval? doc;
        try
        {
            using var stream = new FileStream(PathFor(directory, projectId, entryHash), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes)
                return Deny("the approval file is too large");

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            doc = JsonSerializer.Deserialize<SecretApproval>(bytes);
        }
        catch (FileNotFoundException) { return Deny("this use is not approved"); }
        catch (DirectoryNotFoundException) { return Deny("this use is not approved"); }
        catch (JsonException) { return Deny("the approval file is malformed"); }
        catch (IOException) { return Deny("the approval file cannot be read"); }
        catch (UnauthorizedAccessException) { return Deny("the approval file cannot be read"); }

        if (doc is null || doc.ProjectId is null || doc.ProjectRoot is null || doc.EntryHash is null || doc.ExecutablePin is null || doc.Signature is null)
            return Deny("the approval file is malformed");

        if (!signer.Verify(Payload(doc with { ProjectRoot = NormalizeRoot(doc.ProjectRoot) }), doc.Signature))
            return Deny("the approval signature is invalid");

        if (!string.Equals(doc.ProjectId, projectId, StringComparison.Ordinal))
            return Deny("the approval belongs to another project");

        if (!string.Equals(NormalizeRoot(doc.ProjectRoot), NormalizeRoot(projectRoot), StringComparison.OrdinalIgnoreCase))
            return Deny("the approval belongs to another checkout");

        if (doc.Version < versions.Get(VersionKey(projectId, entryHash)))
            return Deny("replay: the approval is older than the last seen version");

        if (!string.Equals(doc.EntryHash, entryHash, StringComparison.Ordinal))
            return Deny("the manifest entry changed; approve again");

        if (!string.Equals(doc.ExecutablePin, currentPin, StringComparison.Ordinal))
            return Deny("the executable changed since it was approved; approve again");

        return new Decision(true, "approved and unchanged");
    }

    private static string NormalizeRoot(string root) => Path.GetFullPath(root).TrimEnd('\\');

    private static byte[] Payload(SecretApproval a)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        Fingerprint.WriteField(writer, Encoding.UTF8.GetBytes(PayloadTag));
        Fingerprint.WriteField(writer, Encoding.UTF8.GetBytes(a.ProjectId));
        Fingerprint.WriteField(writer, Encoding.UTF8.GetBytes(a.ProjectRoot));
        writer.Write(a.Version);
        Fingerprint.WriteField(writer, Encoding.UTF8.GetBytes(a.EntryHash));
        Fingerprint.WriteField(writer, Encoding.UTF8.GetBytes(a.ExecutablePin));
        writer.Flush();
        return stream.ToArray();
    }

    private static Decision Deny(string reason) => new(false, reason);
}
