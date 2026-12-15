namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Pushes one owner's fired events to its session.</summary>
public delegate Task TimerNotify(IReadOnlyList<TimerEvent> events, CancellationToken ct);

/// <summary>
/// Delivers fired timer events to the owner's session. An owner with no session id (stdio) has nothing to push to, so its events
/// stay queued for timer_list. A session that is gone, or whose transport has closed, throws ObjectDisposedException so the
/// registry drops its timers.
/// </summary>
public sealed class SessionTimerSink(Func<string, TimerNotify?> lookup) : ITimerSink
{
    public async Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct)
    {
        if (owner.Length == 0)
        {
            return;
        }

        var notify = lookup(owner) ?? throw new ObjectDisposedException(owner, "The timer's session is gone.");
        try
        {
            await notify(events, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            throw new ObjectDisposedException(owner, "The timer's session has closed.");
        }
    }
}
