namespace AiDevHelpers.Tray;

/// <summary>
/// Writes BrokerAtLogon (HKLM) through the pinned set-broker-at-logon.ps1, run with a direct UAC launch (one prompt). The script
/// reports only its exit code, so this maps the result to its own messages. A declined prompt leaves the value unchanged.
/// </summary>
public sealed class BrokerAtLogonWriter(IElevatedRunner elevated)
{
    public async Task<ElevatedResult> SetAsync(bool on, CancellationToken ct)
    {
        var value = on ? "1" : "0";
        var result = await elevated.RunAsync(PackageScripts.SetBrokerAtLogon, ["-Value", value], ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            // The launcher's own message says whether the prompt was declined or the script failed; it is shown as is.
            return new ElevatedResult(result.ExitCode, result.Message);
        }

        return new ElevatedResult(0, Strings.Get(on ? "BrokerAtLogonSaved" : "BrokerAtLogonCleared"));
    }
}
