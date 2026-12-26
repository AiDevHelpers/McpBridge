using AiDevHelpers.Common.Logon;
using AiDevHelpers.Host;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class TrayLogonSettingTests
{
    private sealed class FixedRegistry(LogonRead read) : ILogonRegistry
    {
        public LogonRead Read(string root, string subKey, string valueName) => read;

        public void Write(string root, string subKey, string valueName, int value)
        {
        }
    }

    private static LogonRead Absent => new(LogonReadKind.Absent);

    [Fact]
    public void AUserWithNoSidIsUnreadable()
    {
        Assert.Equal(LogonFlag.Unreadable, TrayLogonSetting.For(1, new FixedRegistry(Absent), _ => null));
    }

    [Fact]
    public void AThrowingSidLookupIsUnreadable()
    {
        Assert.Equal(LogonFlag.Unreadable, TrayLogonSetting.For(1, new FixedRegistry(Absent), _ => throw new InvalidOperationException("no session")));
    }

    [Fact]
    public void AnAbsentValueReadsAsOn()
    {
        Assert.Equal(LogonFlag.On, TrayLogonSetting.For(1, new FixedRegistry(Absent), _ => "S-1-5-21-1001"));
    }

    [Fact]
    public void AZeroValueReadsAsOff()
    {
        Assert.Equal(LogonFlag.Off, TrayLogonSetting.For(1, new FixedRegistry(new LogonRead(LogonReadKind.Dword, 0)), _ => "S-1-5-21-1001"));
    }
}
