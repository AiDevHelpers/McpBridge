using AiDevHelpers.Common.Logon;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// How long the elevated broker waits idle before it exits. With BrokerAtLogon on, the broker started by the logon prompt (and any later start)
/// stays up for the whole session: it never exits for idleness. Otherwise it exits after 30 minutes, as before.
/// </summary>
public static class BrokerIdlePolicy
{
    public static readonly TimeSpan DefaultIdle = TimeSpan.FromMinutes(30);

    public static TimeSpan IdleTimeout(LogonFlag brokerAtLogon) => brokerAtLogon == LogonFlag.On ? TimeSpan.MaxValue : DefaultIdle;
}
