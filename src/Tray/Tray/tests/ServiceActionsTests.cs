using System.ServiceProcess;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ServiceActionsTests
{
    private const string Source = @"C:\pkg";

    private sealed class FakeControl : IServiceControl
    {
        public List<string> Calls { get; } = [];

        public void Start() => Calls.Add("start");

        public void Stop() => Calls.Add("stop");

        public void Restart() => Calls.Add("restart");

        public void SetStartMode(ServiceStartType type) => Calls.Add(type switch
        {
            ServiceStartType.Automatic => "auto",
            ServiceStartType.Disabled => "disabled",
            _ => "manual",
        });
    }

    private sealed class FakeRunner(int exitCode) : IElevatedRunner
    {
        public List<string> Commands { get; } = [];

        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct)
        {
            Commands.Add(scriptPath + " " + string.Join(' ', args));
            return Task.FromResult(new ElevatedResult(exitCode, exitCode == 0 ? "done" : "failed"));
        }
    }

    private static ServiceActions Build(FakeControl control, FakeRunner runner, FakeRunner? direct = null) =>
        new(control, direct ?? runner, @"C:\scripts\service-install.ps1", @"C:\scripts\service-uninstall.ps1", @"C:\scripts\service-reinstall.ps1");

    [Fact]
    public async Task InstallPassesSourceFolder()
    {
        var direct = new FakeRunner(0);

        var result = await Build(new FakeControl(), new FakeRunner(0), direct).RunAsync(ServiceAction.Install, ServiceState.NotInstalled, Source, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Contains("-SourceFolder", direct.Commands.Single());
        Assert.Contains(Source, direct.Commands.Single());
    }

    [Fact]
    public async Task UninstallRunsUninstallScript()
    {
        var direct = new FakeRunner(0);

        await Build(new FakeControl(), new FakeRunner(0), direct).RunAsync(ServiceAction.Uninstall, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.StartsWith(@"C:\scripts\service-uninstall.ps1", direct.Commands.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UninstallPassesRemoveLogonSettingsSoARealUninstallClearsThem()
    {
        var direct = new FakeRunner(0);

        await Build(new FakeControl(), new FakeRunner(0), direct).RunAsync(ServiceAction.Uninstall, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.Contains("-RemoveLogonSettings", direct.Commands.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReinstallDoesNotRemoveLogonSettings()
    {
        var direct = new FakeRunner(0);

        await Build(new FakeControl(), new FakeRunner(0), direct).RunAsync(ServiceAction.Reinstall, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.DoesNotContain("-RemoveLogonSettings", direct.Commands.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallAndUninstallRunDirectUacNotScriptHelper()
    {
        var scripthelper = new FakeRunner(0);
        var direct = new FakeRunner(0);
        var actions = Build(new FakeControl(), scripthelper, direct);

        await actions.RunAsync(ServiceAction.Install, ServiceState.NotInstalled, Source, CancellationToken.None);
        await actions.RunAsync(ServiceAction.Uninstall, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.Empty(scripthelper.Commands);
        Assert.Equal(2, direct.Commands.Count);
    }

    [Fact]
    public async Task StartupTypeSetsAutomaticManualOrDisabled()
    {
        var control = new FakeControl();
        var actions = Build(control, new FakeRunner(0));

        await actions.RunAsync(ServiceAction.StartupAutomatic, ServiceState.Running, Source, CancellationToken.None);
        await actions.RunAsync(ServiceAction.StartupManual, ServiceState.Stopped, Source, CancellationToken.None);
        await actions.RunAsync(ServiceAction.StartupDisabled, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.Equal(["auto", "manual", "disabled"], control.Calls);
    }

    [Fact]
    public async Task StartStopRestartUseTheController()
    {
        var control = new FakeControl();
        var actions = Build(control, new FakeRunner(0));

        await actions.RunAsync(ServiceAction.Stop, ServiceState.Running, Source, CancellationToken.None);
        await actions.RunAsync(ServiceAction.Restart, ServiceState.Running, Source, CancellationToken.None);
        await actions.RunAsync(ServiceAction.Start, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.Equal(["stop", "restart", "start"], control.Calls);
    }

    [Fact]
    public async Task NonZeroExitIsReported()
    {
        var result = await Build(new FakeControl(), new FakeRunner(0), new FakeRunner(5)).RunAsync(ServiceAction.Uninstall, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("5", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReinstallRunsOneDirectElevatedScript()
    {
        var direct = new FakeRunner(0);

        var result = await Build(new FakeControl(), new FakeRunner(0), direct).RunAsync(ServiceAction.Reinstall, ServiceState.Running, Source, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Single(direct.Commands);
        Assert.StartsWith(@"C:\scripts\service-reinstall.ps1", direct.Commands[0], StringComparison.Ordinal);
        Assert.Contains(Source, direct.Commands[0]);
    }

    [Fact]
    public async Task ReinstallReportsItsFailure()
    {
        var result = await Build(new FakeControl(), new FakeRunner(0), new FakeRunner(5)).RunAsync(ServiceAction.Reinstall, ServiceState.Stopped, Source, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("5", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActionRefusedWhenRuleForbidsIt()
    {
        var control = new FakeControl();
        var runner = new FakeRunner(0);

        var result = await Build(control, runner).RunAsync(ServiceAction.Start, ServiceState.Running, Source, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Empty(control.Calls);
        Assert.Empty(runner.Commands);
    }
}
