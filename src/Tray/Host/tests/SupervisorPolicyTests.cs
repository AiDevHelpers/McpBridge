using AiDevHelpers.Host;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class SupervisorPolicyTests
{
    // The service starts MCP.Http as a server, so it passes --serve; a program launched any other way does not open a listener.
    [Fact]
    public void TheSupervisorStartsTheHttpMcpWithServe()
    {
        Assert.Equal("--serve", SupervisorPolicy.ServeArguments);
    }

    // A process ended by another process is not a failure of MCP.Http; a DLL init failure is named in the log.
    [Fact]
    public void AnExternalTerminationIsNotAFailureAndIsNamed()
    {
        Assert.True(SupervisorPolicy.IsExternalTermination(1073807364));
        Assert.False(SupervisorPolicy.IsExternalTermination(-1073741502));
        Assert.Equal("0x40010004 (ended by another process)", SupervisorPolicy.DescribeExitCode(1073807364));
        Assert.Contains("DLL initialization failed", SupervisorPolicy.DescribeExitCode(-1073741502));
    }

    // After the give-up limit the supervisor pauses and tries again; it never stops for good.
    [Fact]
    public void TheGiveUpPauseIsFiveMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), SupervisorPolicy.GiveUpRetryDelay);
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
