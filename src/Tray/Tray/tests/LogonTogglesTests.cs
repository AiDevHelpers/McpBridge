using AiDevHelpers.Common.Logon;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class LogonTogglesTests
{
    private const string Sid = "S-1-5-21-1000";

    private sealed class MemoryRegistry : ILogonRegistry
    {
        public Dictionary<(string Root, string Sub, string Name), int> Values { get; } = [];

        public LogonRead Read(string root, string subKey, string valueName) =>
            Values.TryGetValue((root, subKey, valueName), out var v) ? new LogonRead(LogonReadKind.Dword, v) : new LogonRead(LogonReadKind.Absent);

        public void Write(string root, string subKey, string valueName, int value) => Values[(root, subKey, valueName)] = value;
    }

    [Fact]
    public void TrayReadReportsAbsentNotOn()
    {
        var toggles = new LogonToggles(new MemoryRegistry(), Sid, new BrokerAtLogonWriter(new RecordingElevated()), () => false);

        Assert.Equal(LogonReadKind.Absent, toggles.TrayRead().Kind);
    }

    [Fact]
    public void TrayReadWithNullSidIsUnreadable()
    {
        var toggles = new LogonToggles(new MemoryRegistry(), null, new BrokerAtLogonWriter(new RecordingElevated()), () => false);

        Assert.Equal(LogonReadKind.Unreadable, toggles.TrayRead().Kind);
    }

    [Fact]
    public void SetTrayWithEmptySidWritesNothingAndReturnsFalse()
    {
        var registry = new MemoryRegistry();
        var toggles = new LogonToggles(registry, string.Empty, new BrokerAtLogonWriter(new RecordingElevated()), () => false);

        Assert.False(toggles.SetTray(on: true));
        Assert.Empty(registry.Values);
    }

    [Fact]
    public void NotifyTrayChangedRaisesTheCheckboxAndTheWarning()
    {
        var vm = Page(new MemoryRegistry(), new RecordingElevated(), admin: true);
        var raised = new List<string>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName!);

        vm.NotifyTrayChanged();

        Assert.Contains(nameof(ServicesViewModel.TrayAtLogonChecked), raised);
        Assert.Contains(nameof(ServicesViewModel.BrokerAtLogonWarningText), raised);
    }

    private sealed class RecordingElevated : IElevatedRunner
    {
        public List<(string Script, string[] Args)> Calls { get; } = [];

        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct)
        {
            Calls.Add((scriptPath, args));
            return Task.FromResult(new ElevatedResult(0, "done"));
        }
    }

    private static ServicesViewModel Page(MemoryRegistry registry, RecordingElevated elevated, bool admin) =>
        new(
            () => ServiceState.Running,
            new ServiceActions(new FakeControl(), null!, "install.ps1", "uninstall.ps1", "reinstall.ps1"),
            @"C:\pkg",
            logon: new LogonToggles(registry, Sid, new BrokerAtLogonWriter(elevated), () => admin));

    private sealed class FakeControl : IServiceControl
    {
        public void Start() { }

        public void Stop() { }

        public void Restart() { }

        public void SetStartMode(ServiceStartType type) { }
    }

    [Fact]
    public void TrayAtLogonIsCheckedWhenTheValueIsAbsent()
    {
        var vm = Page(new MemoryRegistry(), new RecordingElevated(), admin: false);

        Assert.True(vm.TrayAtLogonChecked);
    }

    [Fact]
    public void UncheckingTrayAtLogonWritesZeroUnderTheUsersSid()
    {
        var registry = new MemoryRegistry();
        var vm = Page(registry, new RecordingElevated(), admin: false);

        vm.SetTrayAtLogon(false);

        Assert.False(vm.TrayAtLogonChecked);
        Assert.Equal(0, registry.Values[("HKU", $@"{Sid}\Software\AiDevHelpers", "TrayAtLogon")]);
    }

    [Fact]
    public void BrokerAtLogonShowsTheHklmValue()
    {
        var registry = new MemoryRegistry();
        registry.Values[("HKLM", @"SOFTWARE\AiDevHelpers", "BrokerAtLogon")] = 1;

        var vm = Page(registry, new RecordingElevated(), admin: true);

        Assert.True(vm.BrokerAtLogonChecked);
    }

    [Fact]
    public async Task AStandardAccountCannotSetBrokerAtLogonAndRunsNothing()
    {
        var elevated = new RecordingElevated();
        var vm = Page(new MemoryRegistry(), elevated, admin: false);

        Assert.False(vm.CanSetBrokerAtLogon);
        await vm.SetBrokerAtLogonAsync(true);

        Assert.Empty(elevated.Calls);
    }

    [Fact]
    public async Task AnAdministratorSetsBrokerAtLogonThroughThePinnedWriterWithValueOne()
    {
        var elevated = new RecordingElevated();
        var vm = Page(new MemoryRegistry(), elevated, admin: true);

        Assert.True(vm.CanSetBrokerAtLogon);
        await vm.SetBrokerAtLogonAsync(true);

        var call = Assert.Single(elevated.Calls);
        Assert.Equal(PackageScripts.SetBrokerAtLogon, call.Script);
        Assert.Equal(["-Value", "1"], call.Args);
    }

    [Fact]
    public void AdministratorIsWarnedWhenBrokerAtLogonIsOnButTheTrayIsNotAtLogon()
    {
        var registry = new MemoryRegistry();
        registry.Values[("HKLM", @"SOFTWARE\AiDevHelpers", "BrokerAtLogon")] = 1;
        registry.Values[("HKU", $@"{Sid}\Software\AiDevHelpers", "TrayAtLogon")] = 0;

        var vm = Page(registry, new RecordingElevated(), admin: true);

        Assert.NotEmpty(vm.BrokerAtLogonWarningText);
    }

    [Fact]
    public void NoWarningWhenTheTrayStartsAtLogon()
    {
        var registry = new MemoryRegistry();
        registry.Values[("HKLM", @"SOFTWARE\AiDevHelpers", "BrokerAtLogon")] = 1;

        var vm = Page(registry, new RecordingElevated(), admin: true);

        Assert.Equal(string.Empty, vm.BrokerAtLogonWarningText);
    }

    [Fact]
    public void NoWarningForAStandardAccount()
    {
        var registry = new MemoryRegistry();
        registry.Values[("HKLM", @"SOFTWARE\AiDevHelpers", "BrokerAtLogon")] = 1;
        registry.Values[("HKU", $@"{Sid}\Software\AiDevHelpers", "TrayAtLogon")] = 0;

        var vm = Page(registry, new RecordingElevated(), admin: false);

        Assert.Equal(string.Empty, vm.BrokerAtLogonWarningText);
    }
}
