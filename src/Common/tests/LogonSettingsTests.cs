using AiDevHelpers.Common.Logon;
using Xunit;

namespace AiDevHelpers.Common.Tests;

public sealed class LogonSettingsTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    private sealed class FakeRegistry : ILogonRegistry
    {
        public Dictionary<(string Root, string SubKey, string Name), LogonRead> Values { get; } = [];

        public HashSet<string> UnloadedRoots { get; } = [];

        public LogonRead Read(string root, string subKey, string valueName)
        {
            if (UnloadedRoots.Contains(root))
            {
                return new LogonRead(LogonReadKind.Unreadable);
            }

            return Values.TryGetValue((root, subKey, valueName), out var found) ? found : new LogonRead(LogonReadKind.Absent);
        }

        public void Write(string root, string subKey, string valueName, int value) =>
            Values[(root, subKey, valueName)] = new LogonRead(LogonReadKind.Dword, value);
    }

    private sealed class ThrowingRegistry : ILogonRegistry
    {
        public LogonRead Read(string root, string subKey, string valueName) => throw new InvalidOperationException("must not read");

        public void Write(string root, string subKey, string valueName, int value) => throw new InvalidOperationException("must not write");
    }

    [Fact]
    public void TrayAtLogonReadReportsAbsent()
    {
        Assert.Equal(LogonReadKind.Absent, LogonSettings.TrayAtLogonRead(new FakeRegistry(), Sid).Kind);
    }

    [Fact]
    public void TrayAtLogonReadReportsWrongType()
    {
        var registry = new FakeRegistry();
        registry.Values[("HKU", TrayKey(Sid), "TrayAtLogon")] = new LogonRead(LogonReadKind.WrongType);

        Assert.Equal(LogonReadKind.WrongType, LogonSettings.TrayAtLogonRead(registry, Sid).Kind);
    }

    [Fact]
    public void TrayAtLogonReadReportsDwordZeroAndOne()
    {
        var registry = new FakeRegistry();
        registry.Write("HKU", TrayKey(Sid), "TrayAtLogon", 0);
        Assert.Equal(new LogonRead(LogonReadKind.Dword, 0), LogonSettings.TrayAtLogonRead(registry, Sid));

        registry.Write("HKU", TrayKey(Sid), "TrayAtLogon", 1);
        Assert.Equal(new LogonRead(LogonReadKind.Dword, 1), LogonSettings.TrayAtLogonRead(registry, Sid));
    }

    [Fact]
    public void TrayAtLogonReadReportsUnreadable()
    {
        var registry = new FakeRegistry();
        registry.UnloadedRoots.Add("HKU");

        Assert.Equal(LogonReadKind.Unreadable, LogonSettings.TrayAtLogonRead(registry, Sid).Kind);
    }

    [Fact]
    public void TrayAtLogonReadWithNullSidIsUnreadableWithoutReadingTheRegistry()
    {
        Assert.Equal(LogonReadKind.Unreadable, LogonSettings.TrayAtLogonRead(new ThrowingRegistry(), null).Kind);
    }

    [Fact]
    public void TrayAtLogonReadReadsTheSignedInUsersSoftwareKey()
    {
        var registry = new FakeRegistry();
        registry.Write("HKU", $"{Sid}\\Software\\AiDevHelpers", "TrayAtLogon", 0);

        Assert.Equal(new LogonRead(LogonReadKind.Dword, 0), LogonSettings.TrayAtLogonRead(registry, Sid));
    }

    private static string TrayKey(string sid) => $"{sid}\\Software\\AiDevHelpers";

    private const string BrokerKey = "SOFTWARE\\AiDevHelpers";

    [Fact]
    public void Tray_absent_reads_as_on()
    {
        Assert.Equal(LogonFlag.On, LogonSettings.TrayAtLogon(new FakeRegistry(), Sid));
    }

    [Fact]
    public void Tray_zero_reads_as_off_and_one_as_on()
    {
        var registry = new FakeRegistry();
        registry.Write("HKU", TrayKey(Sid), "TrayAtLogon", 0);
        Assert.Equal(LogonFlag.Off, LogonSettings.TrayAtLogon(registry, Sid));

        registry.Write("HKU", TrayKey(Sid), "TrayAtLogon", 1);
        Assert.Equal(LogonFlag.On, LogonSettings.TrayAtLogon(registry, Sid));
    }

    [Fact]
    public void Tray_junk_dword_and_wrong_type_count_as_the_default_on()
    {
        var registry = new FakeRegistry();
        registry.Write("HKU", TrayKey(Sid), "TrayAtLogon", 7);
        Assert.Equal(LogonFlag.On, LogonSettings.TrayAtLogon(registry, Sid));

        registry.Values[("HKU", TrayKey(Sid), "TrayAtLogon")] = new LogonRead(LogonReadKind.WrongType);
        Assert.Equal(LogonFlag.On, LogonSettings.TrayAtLogon(registry, Sid));
    }

    [Fact]
    public void Tray_with_no_sid_or_an_unloaded_hive_is_unreadable()
    {
        var registry = new FakeRegistry();
        Assert.Equal(LogonFlag.Unreadable, LogonSettings.TrayAtLogon(registry, null));

        registry.UnloadedRoots.Add("HKU");
        Assert.Equal(LogonFlag.Unreadable, LogonSettings.TrayAtLogon(registry, Sid));
    }

    [Fact]
    public void Broker_absent_reads_as_off()
    {
        Assert.Equal(LogonFlag.Off, LogonSettings.BrokerAtLogon(new FakeRegistry()));
    }

    [Fact]
    public void Broker_one_reads_as_on_and_zero_as_off()
    {
        var registry = new FakeRegistry();
        registry.Write("HKLM", BrokerKey, "BrokerAtLogon", 1);
        Assert.Equal(LogonFlag.On, LogonSettings.BrokerAtLogon(registry));

        registry.Write("HKLM", BrokerKey, "BrokerAtLogon", 0);
        Assert.Equal(LogonFlag.Off, LogonSettings.BrokerAtLogon(registry));
    }

    [Fact]
    public void Broker_junk_wrong_type_and_unreadable_all_count_as_off()
    {
        var registry = new FakeRegistry();
        registry.Write("HKLM", BrokerKey, "BrokerAtLogon", 9);
        Assert.Equal(LogonFlag.Off, LogonSettings.BrokerAtLogon(registry));

        registry.Values[("HKLM", BrokerKey, "BrokerAtLogon")] = new LogonRead(LogonReadKind.WrongType);
        Assert.Equal(LogonFlag.Off, LogonSettings.BrokerAtLogon(registry));

        registry.UnloadedRoots.Add("HKLM");
        Assert.Equal(LogonFlag.Off, LogonSettings.BrokerAtLogon(registry));
    }

    [Fact]
    public void Tray_round_trip_through_the_store_is_read_back()
    {
        var registry = new FakeRegistry();
        LogonSettings.WriteTrayAtLogon(registry, Sid, false);
        Assert.Equal(LogonFlag.Off, LogonSettings.TrayAtLogon(registry, Sid));

        LogonSettings.WriteTrayAtLogon(registry, Sid, true);
        Assert.Equal(LogonFlag.On, LogonSettings.TrayAtLogon(registry, Sid));
    }
}
