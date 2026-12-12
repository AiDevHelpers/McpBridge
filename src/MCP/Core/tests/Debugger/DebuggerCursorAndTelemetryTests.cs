using AiDevHelpers.MCP.Core.Debugger;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Debugger;

public sealed class DebuggerCursorAndTelemetryTests
{
    private static DebuggerEventService NewStore() => new(NullLogger<DebuggerEventService>.Instance);

    [Fact]
    public void Each_recorded_event_gets_the_next_sequence_number()
    {
        DebuggerEventService store = NewStore();
        store.RecordToolExecution("a", 1);
        store.RecordToolExecution("b", 2);

        IReadOnlyList<DebuggerEvent> events = store.GetAllEvents();

        Assert.Equal(new long[] { 1, 2 }, events.Select(e => e.Seq).ToArray());
    }

    [Fact]
    public void Sincesq_returns_only_later_events_oldest_first_up_to_the_limit()
    {
        DebuggerEventService store = NewStore();
        for (int i = 0; i < 5; i++)
        {
            store.RecordToolExecution($"t{i}", i);
        }

        IReadOnlyList<DebuggerEvent> page = store.QueryEvents(sinceSeq: 1, limitCount: 2);

        Assert.Equal(new long[] { 2, 3 }, page.Select(e => e.Seq).ToArray());
    }

    [Fact]
    public void Without_a_cursor_the_newest_events_are_returned_as_before()
    {
        DebuggerEventService store = NewStore();
        for (int i = 0; i < 5; i++)
        {
            store.RecordToolExecution($"t{i}", i);
        }

        IReadOnlyList<DebuggerEvent> latest = store.QueryEvents(limitCount: 2);

        Assert.Equal(new long[] { 4, 5 }, latest.Select(e => e.Seq).ToArray());
    }

    [Fact(Timeout = 60000)]
    public async Task Successful_call_records_one_tool_execution_with_timing()
    {
        DebuggerEventService store = NewStore();

        string result = await DebuggerCallTelemetry.RunAsync(
            store,
            "get_problem_summary",
            "test-client",
            () => Task.FromResult("ok"),
            isError: _ => false);

        Assert.Equal("ok", result);
        DebuggerEvent evt = Assert.Single(store.GetAllEvents());
        Assert.Equal(DebuggerEventType.ToolExecution, evt.EventType);
        Assert.Equal("get_problem_summary", evt.ToolName);
        Assert.Equal("test-client", evt.CallerInfo.ClientName);
        Assert.NotNull(evt.Duration);
        Assert.Equal(DebugSeverity.Info, evt.Severity);
    }

    [Fact(Timeout = 60000)]
    public async Task Error_result_is_recorded_as_an_error_execution()
    {
        DebuggerEventService store = NewStore();

        _ = await DebuggerCallTelemetry.RunAsync(
            store,
            "build_watch",
            null,
            () => Task.FromResult("failed"),
            isError: _ => true);

        DebuggerEvent evt = Assert.Single(store.GetAllEvents());
        Assert.Equal(DebugSeverity.Error, evt.Severity);
    }

    [Fact(Timeout = 60000)]
    public async Task Exception_is_recorded_and_rethrown()
    {
        DebuggerEventService store = NewStore();

        await Assert.ThrowsAsync<InvalidOperationException>(() => DebuggerCallTelemetry.RunAsync<string>(
            store,
            "run_tests",
            null,
            () => throw new InvalidOperationException("boom"),
            isError: _ => false));

        IReadOnlyList<DebuggerEvent> events = store.GetAllEvents();
        Assert.Contains(events, e => e.EventType == DebuggerEventType.Exception && e.ToolName == "run_tests");
        Assert.Contains(events, e => e.EventType == DebuggerEventType.ToolExecution && e.Severity == DebugSeverity.Error);
    }
}
