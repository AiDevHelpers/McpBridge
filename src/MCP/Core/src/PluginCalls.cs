using System.Diagnostics;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// What one plugin's calls are held to, tool calls and button actions alike: a few at once, a time limit, and a block after three
/// unexpected errors within ten minutes. The block lasts until the server restarts: the server cannot write the policy file.
/// </summary>
public sealed class PluginCallGuard(string pluginId, TimeSpan timeout, int maxResultCharacters, int maxConcurrentCalls, Action blocked)
{
    private const int Limit = 3;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly Lock gate = new();
    private readonly Queue<DateTime> errors = new();
    private readonly SemaphoreSlim slots = new(maxConcurrentCalls);

    public string PluginId { get; } = pluginId;

    public int MaxResultCharacters { get; } = maxResultCharacters;

    public bool IsOpen { get; private set; }

    public void RecordError()
    {
        lock (gate)
        {
            var now = DateTime.UtcNow;
            errors.Enqueue(now);
            while (now - errors.Peek() > Window)
            {
                errors.Dequeue();
            }

            if (!IsOpen && errors.Count >= Limit)
            {
                IsOpen = true;
                blocked();
            }
        }
    }

    /// <summary>
    /// Runs one call into the plugin. <c>Refused</c> names a resource when the host gave up (blocked, busy, timed out). A refusal from
    /// the approval or contract gates and the plugin's own errors are thrown; an unexpected error counts against the plugin.
    /// </summary>
    public async Task<(T? Value, string? Refused)> RunAsync<T>(
        IApprovalChannel? channel, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        if (IsOpen)
        {
            return (default, "PluginBlocked");
        }

        var clock = Stopwatch.StartNew();
        if (!await slots.WaitAsync(timeout, cancellationToken).ConfigureAwait(false))
        {
            return (default, "PluginBusy");
        }

        var left = timeout - clock.Elapsed;
        left = left > TimeSpan.Zero ? left : TimeSpan.Zero;
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var deadline = new CallDeadline(stop, left);

        // On its own thread, so a plugin that blocks cannot hold the caller past the timeout.
        Task<T> call;
        using (PluginContractGate.Enter(channel, deadline, stop.Token))
        {
            call = Task.Run(() => work(stop.Token), CancellationToken.None);
        }

        // A call that is given up on keeps its slot until it really ends.
        _ = call.ContinueWith(
            done =>
            {
                _ = done.Exception;
                slots.Release();
                stop.Dispose();
            },
            TaskScheduler.Default);
        try
        {
            return (await call.WaitAsync(stop.Token).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (ex is ApprovalDeniedException or ContractUnavailableException)
        {
            // A refusal is the host's answer, not the plugin crashing.
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            RecordError();
            return (default, "PluginTimedOut");
        }
        catch (Exception ex) when (ex is not (ModelContextProtocol.McpException or OperationCanceledException or ArgumentException or System.Text.Json.JsonException))
        {
            // An error the plugin reports on purpose, a cancel and a call with wrong arguments are not the plugin crashing.
            RecordError();
            throw;
        }
    }
}
