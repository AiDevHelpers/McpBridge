using System.Text.Json;
using ModelContextProtocol.Protocol;
using Microsoft.Extensions.Hosting;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Fires due timers once a second and sweeps idle owners. Delivery goes through <see cref="TimerRegistry"/>'s sink. One failed tick
/// is logged by skipping it; the next tick runs.
/// </summary>
public sealed class TimerTickService(TimerRegistry registry) : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    /// <summary>One pass: fire due timers, then drop idle owners. Exposed so tests can run a pass without waiting.</summary>
    public async Task TickOnceAsync(CancellationToken ct)
    {
        await registry.TickAsync(ct).ConfigureAwait(false);
        registry.SweepIdle();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await TickOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    // One bad pass must not stop every timer. The next pass runs in a second.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}

/// <summary>The notification that tells a client timer events are waiting. The events themselves are read with timer_list.</summary>
public static class TimerNotifications
{
    /// <summary>The notifier for a session that is still connected, or null when it is not.</summary>
    public static TimerNotify? For(string owner, ITimerOwners? owners)
    {
        var server = ControlSession.FindForOwner(owner, sessionId => TimerOwner.Of(sessionId, owners));
        return server is null ? null : (events, _) => server.SendNotificationAsync(
            NotificationMethods.LoggingMessageNotification,
            new LoggingMessageNotificationParams
            {
                Level = LoggingLevel.Info,
                Logger = "AiDevHelpers.Timers",
                Data = Payload(events),
            });
    }

    /// <summary>The data sent with the notification: the fired timer ids. Messages stay in the queue for timer_list.</summary>
    public static JsonElement Payload(IReadOnlyList<TimerEvent> events) =>
        JsonSerializer.SerializeToElement(new { kind = "timers.fired", timerIds = events.Select(e => e.TimerId).ToArray() });
}
