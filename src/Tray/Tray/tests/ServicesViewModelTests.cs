using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ServicesViewModelTests
{
    private sealed class FakeControl : IServiceControl
    {
        public void Start() { }

        public void Stop() { }

        public void Restart() { }

        public void SetStartMode(ServiceStartType type) { }
    }

    private sealed class BlockingRunner(TaskCompletionSource<ElevatedResult> gate) : IElevatedRunner
    {
        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct) => gate.Task;
    }

    [Fact]
    public void StartTypeFollowsTheServiceSetting()
    {
        var type = ServiceStartType.Automatic;
        var vm = new ServicesViewModel(
            () => ServiceState.Running,
            new ServiceActions(new FakeControl(), null!, "install.ps1", "uninstall.ps1", "reinstall.ps1"),
            @"C:\pkg",
            startType: () => type);

        Assert.Equal(ServiceStartType.Automatic, vm.StartType);

        type = ServiceStartType.Disabled;
        vm.Refresh();

        Assert.Equal(ServiceStartType.Disabled, vm.StartType);
    }

    private static ServicesViewModel Build(ServiceState state, IElevatedRunner runner) =>
        new(
            () => state,
            new ServiceActions(new FakeControl(), runner, "install.ps1", "uninstall.ps1", "reinstall.ps1"),
            @"C:\pkg");

    [Fact]
    public async Task CommandsDisabledWhileBusy()
    {
        var gate = new TaskCompletionSource<ElevatedResult>();
        var vm = Build(ServiceState.NotInstalled, new BlockingRunner(gate));
        Assert.True(vm.CanRun(ServiceAction.Install));

        var pending = vm.RunAsync(ServiceAction.Install);

        Assert.True(vm.IsBusy);
        Assert.False(vm.CanRun(ServiceAction.Install));
        gate.SetResult(new ElevatedResult(0, "done"));
        await pending;
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task FailureShowsInStatusLine()
    {
        var gate = new TaskCompletionSource<ElevatedResult>();
        gate.SetResult(new ElevatedResult(5, "denied"));
        var vm = Build(ServiceState.NotInstalled, new BlockingRunner(gate));

        await vm.RunAsync(ServiceAction.Install);

        Assert.Contains("exit 5", vm.StatusLine, StringComparison.Ordinal);
    }

    private sealed class RecordingRunner : IElevatedRunner
    {
        public List<string> Scripts { get; } = [];

        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct)
        {
            Scripts.Add(scriptPath);
            return Task.FromResult(new ElevatedResult(0, "uninstalled"));
        }
    }

    [Fact]
    public async Task SmsUninstallRunsItsScriptElevated()
    {
        var recorder = new RecordingRunner();
        var actions = new ServiceActions(new FakeControl(), recorder, PackageScripts.ServiceInstall, PackageScripts.ServiceUninstall, PackageScripts.ServiceReinstall);
        var vm = new ServicesViewModel(() => ServiceState.Running, actions, @"C:\pkg", elevated: recorder);

        await vm.RunSmsUninstallAsync();

        Assert.Equal([PackageScripts.SmsUninstall], recorder.Scripts);
        Assert.Equal("uninstalled", vm.StatusLine);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoppingTheBrokerDoesNotGoThroughTheBroker(bool restart)
    {
        // A script the broker runs cannot stop it: the broker waits for the script while the script waits for the broker to exit.
        var throughBroker = new RecordingRunner();
        var direct = new RecordingRunner();
        var actions = new ServiceActions(new FakeControl(), throughBroker, PackageScripts.ServiceInstall, PackageScripts.ServiceUninstall, PackageScripts.ServiceReinstall);
        var vm = new ServicesViewModel(
            () => ServiceState.Running, actions, @"C:\pkg",
            elevated: throughBroker,
            broker: () => new BrokerStatusReport(BrokerState.Answering, 1, DateTime.UtcNow),
            brokerStart: _ => Task.FromResult(new BrokerSessionResult(true, string.Empty)),
            brokerStopper: direct);
        vm.RefreshBroker();

        await (restart ? vm.RestartBrokerAsync() : vm.StopBrokerAsync());

        Assert.Empty(throughBroker.Scripts);
        Assert.Equal([PackageScripts.StopBroker], direct.Scripts);
    }

    private sealed class FakeProcesses(params string[] names) : IProcessList
    {
        public IReadOnlyList<string> RunningNames() => names;
    }

    private sealed class RecordingScripts(int exitCode, string message) : IScriptRunner
    {
        public List<string> Ran { get; } = [];

        public List<string[]> Arguments { get; } = [];

        public Task<ElevatedResult> RunAsync(string scriptPath, string[] arguments, CancellationToken ct)
        {
            Ran.Add(scriptPath);
            Arguments.Add(arguments);
            return Task.FromResult(new ElevatedResult(exitCode, message));
        }
    }

    private static ServicesViewModel BuildWithScripts(IProcessList processes, IScriptRunner scripts) =>
        new(
            () => ServiceState.Running,
            new ServiceActions(new FakeControl(), new BlockingRunner(new TaskCompletionSource<ElevatedResult>()), "install.ps1", "uninstall.ps1", "reinstall.ps1"),
            @"C:\pkg",
            processes,
            scripts,
            @"C:\pkg");

    [Fact]
    public async Task ExtensionInstallRunsThePackagedScriptAndShowsItsOutput()
    {
        var scripts = new RecordingScripts(0, "Installed the bridge.");
        var vm = BuildWithScripts(new FakeProcesses(), scripts);

        await vm.InstallExtensionAsync(ExtensionTarget.VsCode);

        Assert.Equal([@"C:\pkg\install-vscode-extension.ps1"], scripts.Ran);
        Assert.Equal("Installed the bridge.", vm.StatusLine);
        Assert.False(vm.IsBusy);
    }

    [Theory]
    [InlineData(ExtensionMode.Install, "Install")]
    [InlineData(ExtensionMode.Reinstall, "Reinstall")]
    [InlineData(ExtensionMode.Repair, "Repair")]
    public async Task ExtensionButtonsPassTheirModeToTheScript(ExtensionMode mode, string expected)
    {
        var scripts = new RecordingScripts(0, "ok");
        var vm = BuildWithScripts(new FakeProcesses(), scripts);

        await vm.InstallExtensionAsync(ExtensionTarget.VsCode, mode);

        Assert.Equal(["-Mode", expected], scripts.Arguments.Single());
    }

    [Fact]
    public async Task ExtensionInstallIsRefusedWhileVisualStudioRuns()
    {
        var scripts = new RecordingScripts(0, "x");
        var vm = BuildWithScripts(new FakeProcesses("devenv"), scripts);

        await vm.InstallExtensionAsync(ExtensionTarget.VisualStudio);

        Assert.Empty(scripts.Ran);
        Assert.Contains("Visual Studio is running", vm.StatusLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExtensionInstallFailureShowsTheExitCode()
    {
        var vm = BuildWithScripts(new FakeProcesses(), new RecordingScripts(1, "code is not on PATH"));

        await vm.InstallExtensionAsync(ExtensionTarget.VsCode);

        Assert.Contains("exit 1", vm.StatusLine, StringComparison.Ordinal);
        Assert.Contains("code is not on PATH", vm.StatusLine, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEarlierResultIsShownInTheStatusLine()
    {
        var vm = Build(ServiceState.Running, new BlockingRunner(new TaskCompletionSource<ElevatedResult>()));

        vm.ShowEarlierResult("Install service finished: ok");

        Assert.Equal("Install service finished: ok", vm.StatusLine);
    }

    [Fact]
    public void BrokerSectionShowsStateAndPidOnlyWhileAnswering()
    {
        var report = new BrokerStatusReport(BrokerState.Answering, 4242, new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc));
        var vm = new ServicesViewModel(
            () => ServiceState.Running,
            new ServiceActions(new FakeControl(), null!, "install.ps1", "uninstall.ps1", "reinstall.ps1"),
            @"C:\pkg",
            broker: () => report);

        vm.RefreshBroker();
        var answering = vm.BrokerStateText;
        Assert.Contains("4242", vm.BrokerDetailText);

        report = new BrokerStatusReport(BrokerState.Silent, null, new DateTime(2026, 12, 24, 11, 0, 0, DateTimeKind.Utc));
        vm.RefreshBroker();
        Assert.NotEqual(answering, vm.BrokerStateText);
        Assert.DoesNotContain("4242", vm.BrokerDetailText);
    }
}
