using AiDevHelpers.Host;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class SupervisorPolicyTests
{
    // At boot there is no logged-on user for a while. Waiting for one is not a failure, so the supervisor must never give up on it.
    [Fact]
    public void WaitingForAUserSessionNeverCountsAsAFailure()
    {
        var failures = RestartBackoff.MaxFailures;

        var (after, delay) = SupervisorPolicy.AfterNoSession(failures);

        Assert.Equal(failures, after);
        Assert.True(delay > TimeSpan.Zero);
    }

    // The service starts MCP.Http as a server, so it passes --serve; a program launched any other way does not open a listener.
    [Fact]
    public void TheSupervisorStartsTheHttpMcpWithServe()
    {
        Assert.Equal("--serve", SupervisorPolicy.ServeArguments);
    }

    // Waiting for a logon used to poll every 5 seconds forever (about 17,000 log lines a day). The wait now grows and then stops at a minute.
    [Fact]
    public void TheNoSessionWaitStartsShortAndBacksOffToAMinute()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), SupervisorPolicy.NoSessionDelay(0));
        Assert.Equal(TimeSpan.FromSeconds(10), SupervisorPolicy.NoSessionDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(60), SupervisorPolicy.NoSessionDelay(10));
        Assert.Equal(TimeSpan.FromSeconds(60), SupervisorPolicy.NoSessionDelay(int.MaxValue));
    }
}
