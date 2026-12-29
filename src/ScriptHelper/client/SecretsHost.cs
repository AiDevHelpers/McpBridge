using AiDevHelpers.Common;
using AiDevHelpers.ScriptHelper.Core;

namespace AiDevHelpers.ScriptHelper.Client;

/// <summary>
/// The elevated side of one secret change, started by the tray. The person confirms what the window names; a value then comes over the
/// tray's pipe. Only the installed copy, in a folder only administrators can write, does this.
/// </summary>
internal static class SecretsHost
{
    private const string TrayProgram = "AiDevHelpers.Tray.exe";

    public static int Run(string pipeName, string[] args)
    {
        var elevation = new WindowsElevationCheck();
        if (!elevation.IsElevated())
        {
            return Refuse("refused: secret changes are started from the tray, with an administrator prompt");
        }

        var folder = AppContext.BaseDirectory;
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar;
        if (!folder.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase))
        {
            return Refuse("refused: secret changes need the installed copy under Program Files");
        }

        if (!new ConsoleConfirmer().Confirm($"Run '{SecretsVerbs.Describe(args)}'? Say yes only if you just asked for this in the tray."))
        {
            return Refuse("declined");
        }

        var reply = new SecretsReply(false, "no request came from the tray");
        var answered = SecretsPipe.Answer(pipeName, Path.Combine(folder, TrayProgram), payload => reply = Change(elevation, args, payload), TimeSpan.FromSeconds(30));
        return answered && reply.Ok ? 0 : Refuse(reply.Message);
    }

    private static SecretsReply Change(IElevationCheck elevation, string[] args, SecretsPayload payload)
    {
        try
        {
            var repository = ConfigRepository.FromEnvironment();
            var config = repository.ScriptHelper;
            Directory.CreateDirectory(repository.Root);
            AdminOnlyDirectory.Ensure(config.DataRoot);
            var paths = SecretsPaths.Under(config.DataRoot);
            AdminOnlyDirectory.EnsurePrivate(paths.Vault);

            var mode = ModeResolver.Resolve(TbsTpmDetector.Tpm20Present(), ModeFile.Read(config.ModePath), allowNoTpm: false);
            if (!mode.Ok)
            {
                return new SecretsReply(false, mode.Reason);
            }

            var tpm = mode.Mode == ProtectionMode.Tpm;
            IKeyProtector protector = tpm ? new TpmKeyProtector() : new DpapiKeyProtector();
            var vault = SecretVault.Open(paths.Vault, protector, upgradeFrom: tpm ? new DpapiKeyProtector() : null);
            IApprovalSigner signer = tpm ? new TpmApprovalSigner(TpmKeys.GetOrCreate(config.KeyName)) : new AclOnlyApprovalSigner();
            var registry = new ProjectRegistry(config.RegistryPath, elevation, new DriveVolumeInfo(),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), AdminOnlyDirectory.Ensure);

            var admin = new SecretsAdmin(
                vault,
                paths,
                () => registry.All().Select(p => new SecretsProject(p.Id, p.Root)).ToList(),
                signer,
                new VersionCounter(config.VersionsDirectory),
                new WindowsExecutablePinner(),
                line => AuditLog.Append(paths.AuditLog, DateTime.UtcNow, line));
            return SecretsVerbs.Run(admin, args, payload);
        }
        catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return new SecretsReply(false, ex is VaultException ? ex.Message : "the vault could not be opened: " + ex.GetType().Name);
        }
    }

    private static int Refuse(string reason)
    {
        Console.Error.WriteLine(reason);
        if (!Console.IsInputRedirected)
        {
            // This window closes when the process ends, so the reason stays up for a moment.
            Thread.Sleep(TimeSpan.FromSeconds(10));
        }

        return 1;
    }
}
