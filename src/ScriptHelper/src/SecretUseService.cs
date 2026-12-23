namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// The broker's secret use for a registered project. The request names a secret, a program, its arguments, a host and a delivery; it
/// holds no value, no input text and no working directory, since neither of those is bound to an approval. The vault is opened per
/// request, so a change made from the tray is seen. The only source is the vault: the elevated broker does not read a user's files.
/// </summary>
public sealed class SecretUseService(
    Func<SecretVault> openVault, string approvalDirectory, IApprovalSigner signer, VersionCounter versions, IExecutablePinner pinner,
    IChildLauncher launcher, Func<SecretUseRequest, bool> ask, Func<string, string> redact, Action<string> audit)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <param name="arguments">Program path, host, delivery, then the program's arguments.</param>
    public BrokerResponse Handle(ProjectEntry project, string secret, IReadOnlyList<string> arguments)
    {
        if (arguments.Count < 3)
            return Refused("a secret use needs a program, a host and a delivery");

        var loaded = SecretManifestLoader.Load(project.Root);
        if (loaded.Manifest is not { } manifest)
            return Refused(string.Join(' ', loaded.Errors));

        var request = new SecretUseRequest(project.Id, project.Root, secret, arguments[0], arguments.Skip(3).ToList(), arguments[1], arguments[2]);
        SecretVault vault;
        try
        {
            vault = openVault();
        }
        catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException)
        {
            return Refused("the vault cannot be opened");
        }

        var runner = new SecretUseRunner(
            new SecretUseAuthorizer(manifest, approvalDirectory, signer, versions, pinner),
            new SecretResolver([new VaultSecretSource(vault)]), launcher, ask, audit, redact);
        var result = runner.Run(request, null, Timeout);
        return result.Outcome == SecretRunOutcome.Ran
            ? new BrokerResponse(true, result.TimedOut ? "timed out" : "ran", result.ExitCode, result.StdOut, result.StdErr)
            : Refused(result.Reason);
    }

    private static BrokerResponse Refused(string reason) => new(false, reason, null, string.Empty, string.Empty);
}
