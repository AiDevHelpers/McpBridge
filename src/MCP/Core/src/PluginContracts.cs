using System.Diagnostics;
using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>The time a plugin call may still run. It stands still while the person is asked.</summary>
public sealed class CallDeadline
{
    private readonly Lock gate = new();
    private readonly CancellationTokenSource stop;
    private TimeSpan left;
    private long started;
    private int paused;

    public CallDeadline(CancellationTokenSource stop, TimeSpan left)
    {
        ArgumentNullException.ThrowIfNull(stop);
        this.stop = stop;
        this.left = left;
        started = Stopwatch.GetTimestamp();
        stop.CancelAfter(left);
    }

    public void Pause()
    {
        lock (gate)
        {
            if (paused++ == 0)
            {
                left -= Stopwatch.GetElapsedTime(started);
                stop.CancelAfter(Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            if (--paused == 0)
            {
                started = Stopwatch.GetTimestamp();
                stop.CancelAfter(left > TimeSpan.Zero ? left : TimeSpan.Zero);
            }
        }
    }
}

/// <summary>
/// The host's say on a call from one plugin into another, by the rules of a direct tool call: either plugin denied refuses; either set to
/// request, either from a dev folder, or a strict policy asks; High and Critical always ask. The person is asked through the channel of
/// the tool call that is running; outside one nobody can be asked, so such a call is refused.
/// </summary>
public sealed class PluginContractGate(
    Func<string, ToolMode?> modeOf, Func<string, bool> isDev, Func<bool> isStrict, Func<string, string, ToolMode>? rowMode = null)
{
    private static readonly AsyncLocal<Scope?> Current = new();

    /// <summary>Makes the running tool call's channel and deadline those of the contract calls it makes.</summary>
    public static IDisposable Enter(IApprovalChannel? channel, CallDeadline? deadline, CancellationToken call)
    {
        var previous = Current.Value;
        var scope = new Scope(channel, deadline, call, previous);
        Current.Value = scope;
        return scope;
    }

    /// <summary>The answer to a request for a ticket.</summary>
    public async ValueTask<bool> ApproveAsync(OperationApprovalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Refused(request, out var ask))
        {
            return false;
        }

        return (!ask && request.Level < DangerLevel.High) || await AskAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asked before every contract call. A dangerous call already holds an approved ticket, so only a refusal stops it here.</summary>
    public bool Allow(OperationApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Refused(request, out var ask))
        {
            return false;
        }

        // The contract method is synchronous, so the plugin's thread waits for the person.
        return !ask || request.Level != DangerLevel.None || AskAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult();
    }

    /// <summary>A built-in plugin's call into a host contract: the stricter of its mode and the service's own item.</summary>
    public bool AllowHost(string caller, string contractId)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(contractId);
        var callerMode = modeOf(caller);
        if (callerMode is null)
        {
            return false;
        }

        // The service's own item can only tighten the caller's mode: the stricter of the two decides.
        var item = rowMode?.Invoke(caller, contractId) ?? callerMode.Value;
        var mode = item > callerMode.Value ? item : callerMode.Value;
        if (mode == ToolMode.Deny)
        {
            return false;
        }

        if (!(isStrict() || mode == ToolMode.Request || isDev(caller)))
        {
            return true;
        }

        // A person must approve; with no approval channel running, nobody can be asked and the call is refused.
        var request = new OperationApprovalRequest(contractId, Strings.Get("HostContractCallReason"), DangerLevel.None, caller, "aidevhelpers.host");
        return AskAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult();
    }

    private bool Refused(OperationApprovalRequest request, out bool ask)
    {
        var strict = isStrict();
        var caller = modeOf(request.Caller);
        var provider = modeOf(request.Provider);
        // The provider's own rows can only tighten.
        if (provider is { } mode && rowMode?.Invoke(request.Provider, request.Operation) is { } row && row > mode)
        {
            provider = row;
        }

        ask = strict || caller == ToolMode.Request || provider == ToolMode.Request || isDev(request.Caller) || isDev(request.Provider);
        return !strict && (caller is null or ToolMode.Deny || provider is null or ToolMode.Deny);
    }

    private static async ValueTask<bool> AskAsync(OperationApprovalRequest request, CancellationToken cancellationToken)
    {
        if (Current.Value is not { } scope)
        {
            return false;
        }

        var arguments = JsonSerializer.Serialize(new { reason = request.Reason, arguments = request.Arguments });
        var subject = new ApprovalSubject(
            Strings.Format("PluginCallTitle", request.Caller, request.Provider),
            Strings.Format("PluginCallDescription", request.Operation, request.Arguments),
            request.Provider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, scope.Call);
        scope.Deadline?.Pause();
        try
        {
            return await ApprovalGate.ApproveAsync(scope.Channel, request.Operation, arguments, () => DateTime.UtcNow, linked.Token, level: request.Level, subject: subject).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            scope.Deadline?.Resume();
        }
    }

    private sealed class Scope(IApprovalChannel? channel, CallDeadline? deadline, CancellationToken call, Scope? previous) : IDisposable
    {
        public IApprovalChannel? Channel { get; } = channel;

        public CallDeadline? Deadline { get; } = deadline;

        public CancellationToken Call { get; } = call;

        public void Dispose() => Current.Value = previous;
    }
}
