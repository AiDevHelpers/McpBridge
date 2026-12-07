using System.Collections.Generic;
using System.Linq;
using AiDevHelpers.Common.Progress;
using AiDevHelpers.MCP.Core.Services;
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
    public const int DefaultStallSeconds = 120;

    /// <summary>The stall threshold for a call: the caller's value, or the server's configured default when the caller gives none.</summary>
    public static int EffectiveStallSeconds(int? requested, int configured) => requested ?? configured;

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
        Func<Task<T>> work,
        int? pid = null,
        IReadOnlyCollection<string>? projectEvents = null)
    {
        var token = context?.Params?.ProgressToken;
        var server = context?.Server;
        var sinks = new List<IProgressSink>();
        if (token is not null && server is not null)
        {
            sinks.Add(new NotificationSink(server, token.Value));
        }

        if (pid is { } instance)
        {
            sinks.Add(new LogSink(instance, phase));
        }

        if (sinks.Count == 0)
        {
            return await work().ConfigureAwait(false);
        }

        var sink = sinks.Count == 1 ? sinks[0] : new FanOutSink(sinks);
        var pulse = new ProgressPulse(
            sink,
            phase,
            TimeSpan.FromSeconds(intervalSeconds ?? DefaultIntervalSeconds),
            TimeSpan.FromSeconds(stallSeconds ?? DefaultStallSeconds));
        using var scope = ProgressContext.Use(sink);
        using var stop = new CancellationTokenSource();
        Task loop = pulse.RunAsync(stop.Token);
        Task? watcher = pid is { } watched
            ? WatchProjectsAsync(watched, pulse, projectEvents ?? ProjectEventNames, stop.Token)
            : null;
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await loop.ConfigureAwait(false);
            if (watcher is not null)
            {
                await watcher.ConfigureAwait(false);
            }
        }
    }

    /// <summary>The project events a caller can ask for. Both are on by default.</summary>
    public static readonly string[] ProjectEventNames = { "projectBuildBegin", "projectBuildDone" };

    /// <summary>Checks the caller's progressEvents names. Null or empty means the defaults.</summary>
    public static string? ValidateEvents(IReadOnlyCollection<string>? names)
    {
        if (names is null || names.Count == 0)
        {
            return null;
        }

        return names.All(name => ProjectEventNames.Contains(name))
            ? null
            : Strings.Format("ProgressEventsUnknown", string.Join(", ", ProjectEventNames));
    }

    /// <summary>
    /// Copies the instance's project build events that arrive during the call into the progress log, and marks the project in
    /// progress on the pulse. Polls once a second. If the instance is not subscribed, it stops quietly.
    /// </summary>
    private static async Task WatchProjectsAsync(int pid, ProgressPulse pulse, IReadOnlyCollection<string> names, CancellationToken ct)
    {
        long seen = EventSubscriptions.LastSeq(pid);
        while (true)
        {
            var stopping = ct.IsCancellationRequested;
            if (!stopping)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    stopping = true;
                }
            }

            // Once the call has ended, one more read copies the events that arrived after the last poll.
            IReadOnlyList<(long Seq, string Name, string Json)> fresh;
            try
            {
                fresh = EventSubscriptions.Since(pid, seen, names);
            }
            catch (Exception)
            {
                return;
            }

            foreach (var evt in fresh)
            {
                seen = Math.Max(seen, evt.Seq);
                using var doc = System.Text.Json.JsonDocument.Parse(evt.Json);
                var data = doc.RootElement.TryGetProperty("data", out var d) ? d.Clone() : default;
                ProgressLog.Add(pid, evt.Name, data);
                if (evt.Name == "projectBuildBegin" && data.ValueKind == System.Text.Json.JsonValueKind.Object
                    && data.TryGetProperty("project", out var project) && project.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    pulse.Touch(project.GetString());
                }
                else
                {
                    pulse.Touch();
                }
            }

            if (stopping)
            {
                return;
            }
        }
    }

    /// <summary>Writes each heartbeat to the instance's progress log, for clients that do not read progress notices.</summary>
    private sealed class LogSink(int pid, string phase) : IProgressSink
    {
        public void Report(ProgressNote note) => ProgressLog.Add(pid, "heartbeat", new
        {
            phase,
            current = note.Current,
            elapsedSeconds = (int)note.Elapsed.TotalSeconds,
            sinceActivitySeconds = (int)note.SinceActivity.TotalSeconds,
            stalled = note.Stalled,
        });
    }

    /// <summary>Hands each heartbeat to several sinks.</summary>
    private sealed class FanOutSink(IReadOnlyList<IProgressSink> sinks) : IProgressSink
    {
        public void Report(ProgressNote note)
        {
            foreach (var sink in sinks)
            {
                sink.Report(note);
            }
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

