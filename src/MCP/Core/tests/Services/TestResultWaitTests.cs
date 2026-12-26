using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class TestResultWaitTests
{
    private const string Finished = """{"ok":true,"total":2,"passed":2,"failed":0}""";
    private const string Running = """{"ok":false,"running":true,"error":"still running"}""";
    private const string Absent = """{"ok":false,"running":false,"error":"no run"}""";

    private static Func<Task<string>> Sequence(params string[] replies)
    {
        var index = 0;
        return () => Task.FromResult(replies[Math.Min(index++, replies.Length - 1)]);
    }

    private static Task NoDelay(TimeSpan _, CancellationToken __) => Task.CompletedTask;

    [Fact]
    public async Task AFinishedResultIsReturnedAtOnce()
    {
        var reply = await TestResultWait.WaitAsync(Sequence(Finished), 60, NoDelay, CancellationToken.None);

        Assert.Equal(Finished, reply);
    }

    [Fact]
    public async Task ARunningRunIsPolledUntilItFinishes()
    {
        var reply = await TestResultWait.WaitAsync(Sequence(Running, Running, Finished), 60, NoDelay, CancellationToken.None);

        Assert.Equal(Finished, reply);
    }

    [Fact]
    public async Task ARunThatNeverFinishesReturnsItsLastStateAtTheTimeout()
    {
        var reply = await TestResultWait.WaitAsync(Sequence(Running), 3, NoDelay, CancellationToken.None);

        Assert.Equal(Running, reply);
    }

    [Fact]
    public async Task NothingStartingGivesNotStartedAtTheTimeout()
    {
        var reply = await TestResultWait.WaitAsync(Sequence(Absent), 3, NoDelay, CancellationToken.None);

        Assert.Contains("\"state\":\"not_started\"", reply);
        Assert.Contains("\"discovered\":false", reply);
    }

    [Fact]
    public async Task ZeroTimeoutReadsOnce()
    {
        var calls = 0;
        Func<Task<string>> read = () => { calls++; return Task.FromResult(Running); };

        await TestResultWait.WaitAsync(read, 0, NoDelay, CancellationToken.None);

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task DiscoveredRunThatIsStillPollingCountsDiscovered()
    {
        var delays = 0;
        Task Count(TimeSpan _, CancellationToken __) { delays++; return Task.CompletedTask; }

        var reply = await TestResultWait.WaitAsync(Sequence(Absent, Running, Running), 2, Count, CancellationToken.None);

        Assert.Contains("\"running\":true", reply);
        Assert.True(delays >= 1);
    }
}
