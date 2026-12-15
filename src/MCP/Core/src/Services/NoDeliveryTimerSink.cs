namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// The sink until push delivery exists (plan unit 4): fired events stay queued and reach the client through timer_list.
/// </summary>
public sealed class NoDeliveryTimerSink : ITimerSink
{
    public Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct) => Task.CompletedTask;
}
