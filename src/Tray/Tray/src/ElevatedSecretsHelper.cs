using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Claims;
using System.Security.Principal;
using AiDevHelpers.ScriptHelper.Core;

namespace AiDevHelpers.Tray;

/// <summary>
/// Starts the installed scripthelper.exe with an administrator prompt and passes it the payload over a one-shot pipe, to that process
/// only. A user who is not an administrator is refused first: the prompt would run the change as another account.
/// </summary>
public sealed class ElevatedSecretsHelper(string packageFolder) : ISecretsHelper
{
    private const int ErrorCancelled = 1223;
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    public async Task<SecretsReply> RunAsync(string[] args, SecretsPayload payload, CancellationToken ct)
    {
        if (!IsAdministratorAccount())
        {
            return new SecretsReply(false, Strings.Get("SecretsNeedsAdmin"));
        }

        var name = "AiDevHelpers.Secrets." + Guid.NewGuid().ToString("N");
        using var pipe = SecretsPipe.Create(name);
        var start = new ProcessStartInfo(Path.Combine(packageFolder, "scripthelper.exe"))
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = WindowsArguments.Join(["secrets", name, .. args]),
        };

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return new SecretsReply(false, Strings.Get("SecretsNotStarted"));
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Limit);
            var serving = SecretsPipe.ServeAsync(pipe, () => process.Id, payload, limit.Token);
            _ = process.WaitForExitAsync(ct).ContinueWith(_ => limit.CancelAfter(TimeSpan.FromSeconds(2)), ct, TaskContinuationOptions.None, TaskScheduler.Default);
            return await serving ?? new SecretsReply(false, Strings.Get("SecretsNoReply"));
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return new SecretsReply(false, Strings.Get("SecretsDeclined"));
        }
        catch (Win32Exception)
        {
            return new SecretsReply(false, Strings.Get("SecretsNotStarted"));
        }
    }

    // An administrator's unelevated token still lists the group, as deny-only.
    private static bool IsAdministratorAccount()
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value;
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Claims.Any(c => c.Value == administrators && c.Type is ClaimTypes.GroupSid or ClaimTypes.DenyOnlySid);
    }
}
