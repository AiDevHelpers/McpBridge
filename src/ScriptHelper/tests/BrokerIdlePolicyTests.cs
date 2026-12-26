using AiDevHelpers.Common.Logon;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class BrokerIdlePolicyTests
{
    [Fact]
    public void WithBrokerAtLogonOnTheBrokerNeverExitsForIdleness()
    {
        Assert.Equal(TimeSpan.MaxValue, BrokerIdlePolicy.IdleTimeout(LogonFlag.On));
    }

    [Fact]
    public void WithBrokerAtLogonOffTheBrokerExitsAfterThirtyMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), BrokerIdlePolicy.IdleTimeout(LogonFlag.Off));
    }
}
