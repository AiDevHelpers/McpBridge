using AiDevHelpers.ScriptHelper.Core;

namespace AiDevHelpers.Tray;

/// <summary>
/// The tray's own broker watchdog. It runs for the life of the tray: each tick checks the elevated broker and, when it is silent,
/// starts it through the elevation prompt. A declined prompt stops it until the next tray start, so it never asks again on its own.
/// </summary>
public sealed class BrokerWatchdog(Func<CancellationToken, Task<BrokerSessionResult>> ensure, Func<bool>? isEnabled = null)
{
    private readonly Func<bool> _isEnabled = isEnabled ?? (() => true);

    /// <summary>How often the broker is checked after the first attempt.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    /// <summary>True once the user declined the prompt; the watchdog then stays quiet until the tray restarts.</summary>
    public bool GaveUp { get; private set; }

    /// <summary>One check. Returns null when the watchdog has given up or the run-at-login setting is off, and asks nothing.</summary>
    public async Task<BrokerSessionResult?> TickAsync(CancellationToken ct)
    {
        if (GaveUp || !_isEnabled())
        {
            return null;
        }

        var result = await ensure(ct);
        if (result.Declined)
        {
            GaveUp = true;
        }

        return result;
    }

    /// <summary>Checks now, then every <see cref="Interval"/>, until the tray exits or the watchdog gives up.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Interval);
        await TickSafelyAsync(ct);
        while (!GaveUp && await timer.WaitForNextTickAsync(ct))
        {
            await TickSafelyAsync(ct);
        }
    }

    private async Task TickSafelyAsync(CancellationToken ct)
    {
        try
        {
            await TickAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The tray is exiting.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"broker watchdog check failed: {ex.Message}");
        }
    }
}
