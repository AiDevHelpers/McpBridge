using AiDevHelpers.Common.Progress;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Sends a long tool call's heartbeats to the caller as MCP progress notices, when the caller asked for them with a progress
/// token. Without a token the call runs as before. The caller sets the timing; the server only checks the ranges.
/// </summary>
internal static class ProgressReporter
{
    public const int MinIntervalSeconds = 5;
    public const int MaxIntervalSeconds = 300;
    public const int DefaultIntervalSeconds = 15;
    public const int MinStallSeconds = 10;
    public const int MaxStallSeconds = 3600;
    public const int DefaultStallSeconds = 60;

    /// <summary>Refuses a timing the caller gave that is out of range. Null means the default.</summary>
    public static string? Validate(int? intervalSeconds, int? stallSeconds)
    {
        if (intervalSeconds is { } interval && (interval < MinIntervalSeconds || interval > MaxIntervalSeconds))
        {
            return Strings.Format("ProgressIntervalRange", MinIntervalSeconds, MaxIntervalSeconds);
        }

        if (stallSeconds is { } stall && (stall < MinStallSeconds || stall > MaxStallSeconds))
        {
            return Strings.Format("ProgressStallRange", MinStallSeconds, MaxStallSeconds);
        }

        return null;
    }

    /// <summary>The line a progress notice carries, for example "build: Core, 45 s elapsed".</summary>
    public static string Describe(ProgressNote note)
    {
        var item = note.Current is null ? note.Phase : Strings.Format("ProgressItem", note.Phase, note.Current);
        var line = Strings.Format("ProgressLine", item, (int)note.Elapsed.TotalSeconds);
        return note.Stalled ? Strings.Format("ProgressStalledLine", line, (int)note.SinceActivity.TotalSeconds) : line;
    }

    /// <summary>
    /// Runs <paramref name="work"/>. When the call carries a progress token, a heartbeat goes to the caller for the length of
    /// the call, and the running command helpers report through the same sink (<see cref="ProgressContext"/>).
    /// </summary>
    public static async Task<T> RunAsync<T>(
        RequestContext<CallToolRequestParams>? context,
        string phase,
        int? intervalSeconds,
        int? stallSeconds,
        Func<Task<T>> work)
    {
        var token = context?.Params?.ProgressToken;
        var server = context?.Server;
        if (token is null || server is null)
        {
            return await work().ConfigureAwait(false);
        }

        var sink = new NotificationSink(server, token.Value);
        var pulse = new ProgressPulse(
            sink,
            phase,
            TimeSpan.FromSeconds(intervalSeconds ?? DefaultIntervalSeconds),
            TimeSpan.FromSeconds(stallSeconds ?? DefaultStallSeconds));
        using var scope = ProgressContext.Use(sink);
        using var stop = new CancellationTokenSource();
        Task loop = pulse.RunAsync(stop.Token);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await loop.ConfigureAwait(false);
        }
    }

    /// <summary>Sends each heartbeat as a progress notice. Best effort: a failed send never fails the call.</summary>
    private sealed class NotificationSink(McpServer server, ProgressToken token) : IProgressSink
    {
        private int _count;

        public void Report(ProgressNote note)
        {
            var value = new ProgressNotificationParams
            {
                ProgressToken = token,
                Progress = new ProgressNotificationValue
                {
                    Progress = Interlocked.Increment(ref _count),
                    Message = Describe(note),
                },
            };
            _ = SendAsync(value);
        }

        private async Task SendAsync(ProgressNotificationParams value)
        {
            try
            {
                await server.NotifyProgressAsync(value, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The caller may have gone away; the call still completes.
            }
        }
    }
}

