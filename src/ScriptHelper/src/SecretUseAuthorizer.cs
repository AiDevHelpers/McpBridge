namespace AiDevHelpers.ScriptHelper.Core;

public enum SecretUseKind
{
    /// <summary>Matches a signed approval: runs without a prompt.</summary>
    Allow,

    /// <summary>Not covered by an approval: the tray asks, and the answer is Allow once. It never becomes a standing grant.</summary>
    Ask,

    /// <summary>Forbidden whatever anyone answers (an interpreter, a secret in an argument, a malformed request).</summary>
    Deny,
}

public sealed record SecretUseDecision(SecretUseKind Kind, string Reason, SecretUseEntry? Entry = null);

/// <param name="ExecutablePath">The resolved absolute path of the program that will run.</param>
/// <param name="Args">The exact arguments it will get.</param>
/// <param name="Host">The destination host the use is for.</param>
/// <param name="Delivery"><c>stdin</c> or <c>env:NAME</c>.</param>
public sealed record SecretUseRequest(string ProjectId, string ProjectRoot, string Secret, string ExecutablePath, IReadOnlyList<string> Args, string Host, string Delivery);

/// <summary>
/// Decides one use of a secret. It consults only the manifest and the secret approvals: there is no path from here to the script
/// allow-all, folder-allow or user-allow approvals, or to a remembered "always allow", so none of them can release a secret.
/// A use with no approval is <see cref="SecretUseKind.Ask"/>, never Allow.
/// </summary>
public sealed class SecretUseAuthorizer(SecretManifest manifest, string approvalDirectory, IApprovalSigner signer, VersionCounter versions, IExecutablePinner pinner)
{
    public SecretUseDecision Authorize(SecretUseRequest request)
    {
        if (!SecretVault.IsValidName(request.Secret))
            return Deny("not a valid secret name");

        if (!Path.IsPathFullyQualified(request.ExecutablePath))
            return Deny("the executable must be a resolved absolute path");

        var fileName = Path.GetFileName(request.ExecutablePath);
        if (SecretManifestParser.IsInterpreter(fileName))
            return Deny($"'{fileName}' is an interpreter or build tool and cannot receive a secret");

        if (!SecretManifestParser.IsValidDelivery(request.Delivery))
            return Deny("the delivery must be stdin or an ordinary environment variable");

        if (request.Args.Any(a => a.Contains("{{secret", StringComparison.OrdinalIgnoreCase)))
            return Deny("a secret never goes in an argument");

        if (SecretPromptText.WouldCut(request))
            return Deny("a field is too long to be shown in full, so it cannot be approved");

        var entry = manifest.Entries.FirstOrDefault(e => e.Secret == request.Secret && e.Matches(fileName, request.Args, request.Host, request.Delivery));
        if (entry is null)
            return new SecretUseDecision(SecretUseKind.Ask, "no manifest entry covers this secret, program, arguments, host and delivery");

        var pin = pinner.Pin(request.ExecutablePath, entry.Pin);
        if (pin is null)
            return new SecretUseDecision(SecretUseKind.Ask, $"the executable cannot be pinned by {entry.Pin}", entry);

        var check = SecretApprovalStore.Check(approvalDirectory, signer, versions, request.ProjectId, request.ProjectRoot, entry.Hash(), pin);
        return check.Allowed
            ? new SecretUseDecision(SecretUseKind.Allow, check.Reason, entry)
            : new SecretUseDecision(SecretUseKind.Ask, check.Reason, entry);
    }

    /// <summary>Records an administrator's approval of <paramref name="entry"/> for the executable at <paramref name="executablePath"/>. Refused when the executable cannot be pinned.</summary>
    public Decision Approve(SecretUseEntry entry, string executablePath, string projectId, string projectRoot)
    {
        if (!Path.IsPathFullyQualified(executablePath) || SecretManifestParser.IsInterpreter(Path.GetFileName(executablePath)))
            return new Decision(false, "the executable must be a resolved absolute path and not an interpreter");

        var pin = pinner.Pin(executablePath, entry.Pin);
        if (pin is null)
            return new Decision(false, $"the executable cannot be pinned by {entry.Pin}");

        SecretApprovalStore.Approve(approvalDirectory, projectId, projectRoot, entry.Hash(), pin, signer, versions);
        return new Decision(true, "approved");
    }

    /// <summary>Withdraws the approval; a restored copy of its file is then a replay.</summary>
    public void Revoke(SecretUseEntry entry, string projectId) =>
        SecretApprovalStore.Revoke(approvalDirectory, projectId, entry.Hash(), versions);

    private static SecretUseDecision Deny(string reason) => new(SecretUseKind.Deny, reason);
}
