using System.Diagnostics;
using System.Threading;
using AiDevHelpers.ScriptHelper.Core;

namespace AiDevHelpers.Tray;

/// <summary>
/// The tray's own broker prompt, once per tray process start. With BrokerAtLogon on and an administrator signed in, the first call asks for the
/// elevated broker (one UAC prompt). Later calls in this tray process ask nothing: a decline, a Stop or a broker exit does not prompt again here.
/// A killed tray relaunches and prompts once more. A setting turned on later applies at the next tray start.
/// </summary>
public sealed class BrokerWatchdog(
    Func<CancellationToken, Task<BrokerSessionResult>> ensure,
    Func<bool> isEnabled,
    Func<bool> isAdministrator)
{
    private int _attempted;

    /// <summary>Runs the logon check the first time in this tray process; every later call returns null and asks nothing.</summary>
    public async Task<BrokerSessionResult?> RunOnceAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _attempted, 1) == 1)
        {
            return null;
        }

        if (!isAdministrator())
        {
            Trace.TraceInformation("broker logon check skipped: a standard account gets no elevation prompt");
            return null;
        }

        if (!isEnabled())
        {
            Trace.TraceInformation("broker logon check skipped: BrokerAtLogon is off");
            return null;
        }

        Trace.TraceInformation("broker logon check: asking for the broker once in this tray process");
        return await ensure(ct);
    }
}
