using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ServicesViewModelTests
{
    private const string TrayPath = @"C:\Program Files\AiDevHelpers\AiDevHelpers.Tray.exe";

    private sealed class FakeControl : IServiceControl
    {
        public void Start() { }

        public void Stop() { }

        public void Restart() { }

        public void SetStartMode(bool automatic) { }
    }

    private sealed class BlockingRunner(TaskCompletionSource<ElevatedResult> gate) : IElevatedRunner
    {
        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct) => gate.Task;
    }

    private sealed class FakeRunKey : IRunKey
    {
        public string? Value { get; private set; }

        public string? Get() => Value;

        public void Set(string value) => Value = value;

        public void Delete() => Value = null;
    }

    private static ServicesViewModel Build(ServiceState state, IElevatedRunner runner, FakeRunKey key) =>
        new(
            () => state,
            new ServiceActions(new FakeControl(), runner, "install.ps1", "uninstall.ps1"),
            new RunAtLogin(key, TrayPath),
            @"C:\pkg");

    [Fact]
    public async Task CommandsDisabledWhileBusy()
    {
        var gate = new TaskCompletionSource<ElevatedResult>();
        var vm = Build(ServiceState.NotInstalled, new BlockingRunner(gate), new FakeRunKey());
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
        var vm = Build(ServiceState.NotInstalled, new BlockingRunner(gate), new FakeRunKey());

        await vm.RunAsync(ServiceAction.Install);

        Assert.Contains("exit 5", vm.StatusLine, StringComparison.Ordinal);
    }

    [Fact]
    public void RunAtLoginToggleUpdatesRegistry()
    {
        var key = new FakeRunKey();
        var vm = Build(ServiceState.Running, new BlockingRunner(new TaskCompletionSource<ElevatedResult>()), key);

        vm.SetRunAtLogin(true);
        Assert.True(vm.RunAtLoginEnabled);
        Assert.Equal("\"" + TrayPath + "\"", key.Value);

        vm.SetRunAtLogin(false);
        Assert.False(vm.RunAtLoginEnabled);
        Assert.Null(key.Value);
    }
}
