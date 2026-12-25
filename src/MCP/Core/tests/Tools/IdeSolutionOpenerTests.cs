using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class SolutionFinderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "solfind-" + Guid.NewGuid().ToString("N"));

    public SolutionFinderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ASlnxIsFoundWhenThereIsNoSln()
    {
        File.WriteAllText(Path.Combine(_dir, "App.slnx"), string.Empty);

        Assert.Equal(Path.Combine(_dir, "App.slnx"), SolutionFinder.Find(_dir));
    }

    [Fact]
    public void ASlnxIsPreferredOverASln()
    {
        File.WriteAllText(Path.Combine(_dir, "App.slnx"), string.Empty);
        File.WriteAllText(Path.Combine(_dir, "Old.sln"), string.Empty);

        Assert.Equal(Path.Combine(_dir, "App.slnx"), SolutionFinder.Find(_dir));
        Assert.Equal(Path.Combine(_dir, "Old.sln"), SolutionFinder.IgnoredSln(_dir));
    }

    [Fact]
    public void ASlnIsUsedAloneWithNoIgnoredNotice()
    {
        File.WriteAllText(Path.Combine(_dir, "Old.sln"), string.Empty);

        Assert.Equal(Path.Combine(_dir, "Old.sln"), SolutionFinder.Find(_dir));
        Assert.Null(SolutionFinder.IgnoredSln(_dir));
    }

    [Fact]
    public void NoSolutionGivesNull()
    {
        Assert.Null(SolutionFinder.Find(_dir));
    }
}

public sealed class IdeSolutionOpenerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "opener-" + Guid.NewGuid().ToString("N"));
    private readonly string _sln;

    public IdeSolutionOpenerTests()
    {
        Directory.CreateDirectory(_dir);
        _sln = Path.Combine(_dir, "App.sln");
        File.WriteAllText(_sln, string.Empty);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class FakeLauncher(bool broker, string? devenvError = null) : ISolutionLauncher
    {
        public int DevenvCalls { get; private set; }

        public string? LaunchDevenv(string solutionPath, out int? pid)
        {
            DevenvCalls++;
            pid = null; // no pid, so no starting marker is written in tests
            return devenvError;
        }

        public Task<(bool Used, string? Error)> TryBrokerLaunchAsync(string solutionPath, CancellationToken ct) =>
            Task.FromResult((broker, (string?)null));
    }

    private static VsInstance Instance(string sln) => new(4242, "AiDevHelpers.VS.4242", sln, DateTime.UtcNow, "VisualStudio", []);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(Timeout = 60000)]
    public async Task MissingSolution_ReportsErrorWithoutLaunching()
    {
        var launcher = new FakeLauncher(broker: false);
        var opener = new IdeSolutionOpener(launcher, _ => null, _ => true, (d, ct) => Task.CompletedTask, () => DateTime.UtcNow, TimeSpan.FromSeconds(1));

        var json = Parse(await opener.OpenAsync(Path.Combine(_dir, "Missing.sln"), CancellationToken.None));

        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.Equal(0, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task RunningInstance_IsReusedWithoutLaunching()
    {
        var launcher = new FakeLauncher(broker: false);
        var opener = new IdeSolutionOpener(launcher, _ => Instance(_sln), _ => true, (d, ct) => Task.CompletedTask, () => DateTime.UtcNow, TimeSpan.FromSeconds(1));

        var json = Parse(await opener.OpenAsync(_sln, CancellationToken.None));

        Assert.True(json.GetProperty("already_running").GetBoolean());
        Assert.Equal(0, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task SolutionHeldByAnotherChat_IsNotReusedOrLaunched()
    {
        var launcher = new FakeLauncher(broker: false);
        var opener = new IdeSolutionOpener(launcher, _ => Instance(_sln), _ => true, (d, ct) => Task.CompletedTask, () => DateTime.UtcNow, TimeSpan.FromSeconds(1));
        await opener.OpenForChatAsync(_sln, "chat-a", CancellationToken.None);

        var json = Parse(await opener.OpenForChatAsync(_sln, "chat-b", CancellationToken.None));

        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.True(json.GetProperty("held_by_other_chat").GetBoolean());
        Assert.Equal(0, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task SameChat_SwitchingSolution_ClosesItsPreviousInstanceFirst()
    {
        var other = Path.Combine(_dir, "Other.sln");
        File.WriteAllText(other, string.Empty);
        var launcher = new FakeLauncher(broker: false);
        var closed = new List<string>();
        var opener = new IdeSolutionOpener(
            launcher,
            p => (p == _sln && closed.Count == 0) || (p == other && launcher.DevenvCalls > 0) ? Instance(p) : null,
            _ => true,
            (d, ct) => Task.CompletedTask,
            () => DateTime.UtcNow,
            TimeSpan.FromSeconds(1),
            closeAsync: (path, ct) =>
            {
                closed.Add(path);
                return Task.FromResult<string?>(null);
            });
        await opener.OpenForChatAsync(_sln, "chat-a", CancellationToken.None);

        var json = Parse(await opener.OpenForChatAsync(other, "chat-a", CancellationToken.None));

        Assert.True(json.GetProperty("ok").GetBoolean());
        Assert.Equal(new[] { _sln }, closed);
        Assert.Equal(1, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task LockOfAClosedInstance_IsReleasedForAnotherChat()
    {
        var launcher = new FakeLauncher(broker: false);
        var alive = true;
        var opener = new IdeSolutionOpener(launcher, _ => alive || launcher.DevenvCalls > 0 ? Instance(_sln) : null, _ => true, (d, ct) => Task.CompletedTask, () => DateTime.UtcNow, TimeSpan.FromSeconds(1));
        await opener.OpenForChatAsync(_sln, "chat-a", CancellationToken.None);
        alive = false;

        var json = Parse(await opener.OpenForChatAsync(_sln, "chat-b", CancellationToken.None));

        Assert.True(json.GetProperty("ok").GetBoolean());
        Assert.Equal(1, launcher.DevenvCalls);
    }

    private sealed class EditionLauncher(string expected) : ISolutionLauncher
    {
        public int DevenvCalls { get; private set; }

        public string? ExpectedDevenv(string solutionPath) => expected;

        public string? LaunchDevenv(string solutionPath, out int? pid)
        {
            DevenvCalls++;
            pid = null;
            return null;
        }

        public Task<(bool Used, string? Error)> TryBrokerLaunchAsync(string solutionPath, CancellationToken ct) =>
            Task.FromResult((false, (string?)null));
    }

    [Fact(Timeout = 60000)]
    public async Task InstanceOfAnotherEdition_IsNotReused()
    {
        var launcher = new EditionLauncher(@"C:\VS\Insiders\Common7\IDE\devenv.exe");
        var opener = new IdeSolutionOpener(
            launcher,
            _ => Instance(_sln),
            _ => true,
            (d, ct) => Task.CompletedTask,
            () => DateTime.UtcNow,
            TimeSpan.FromMilliseconds(200),
            _ => @"C:\VS\Community\Common7\IDE\devenv.exe");

        await opener.OpenAsync(_sln, CancellationToken.None);

        Assert.Equal(1, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task InstanceOfTheSameEdition_IsStillReused()
    {
        var launcher = new EditionLauncher(@"C:\VS\Insiders\Common7\IDE\devenv.exe");
        var opener = new IdeSolutionOpener(
            launcher,
            _ => Instance(_sln),
            _ => true,
            (d, ct) => Task.CompletedTask,
            () => DateTime.UtcNow,
            TimeSpan.FromSeconds(1),
            _ => @"C:\VS\Insiders\Common7\IDE\devenv.exe");

        var json = Parse(await opener.OpenAsync(_sln, CancellationToken.None));

        Assert.True(json.GetProperty("already_running").GetBoolean());
        Assert.Equal(0, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task BrokerLaunch_SkipsDevenvAndWaitsForTheBridge()
    {
        var launcher = new FakeLauncher(broker: true);
        var polls = 0;
        var opener = new IdeSolutionOpener(
            launcher,
            _ => ++polls >= 2 ? Instance(_sln) : null,
            _ => true,
            (d, ct) => Task.CompletedTask,
            () => DateTime.UtcNow,
            TimeSpan.FromSeconds(30));

        var json = Parse(await opener.OpenAsync(_sln, CancellationToken.None));

        Assert.True(json.GetProperty("ok").GetBoolean());
        Assert.True(json.GetProperty("bridge_ready").GetBoolean());
        Assert.Equal(0, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task BridgeThatNeverAnswers_TimesOutAsNotReady()
    {
        var clock = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var launcher = new FakeLauncher(broker: false);
        var opener = new IdeSolutionOpener(
            launcher,
            _ => null,
            _ => false,
            (d, ct) => { clock = clock.Add(d); return Task.CompletedTask; },
            () => clock,
            TimeSpan.FromSeconds(2));

        var json = Parse(await opener.OpenAsync(_sln, CancellationToken.None));

        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.False(json.GetProperty("bridge_ready").GetBoolean());
        Assert.Equal(1, launcher.DevenvCalls);
    }

    [Fact(Timeout = 60000)]
    public async Task CancelledWait_StopsThePolling()
    {
        using var cts = new CancellationTokenSource();
        var opener = new IdeSolutionOpener(
            new FakeLauncher(broker: false),
            _ => null,
            _ => false,
            (d, ct) => { cts.Cancel(); return Task.FromCanceled(ct); },
            () => DateTime.UtcNow,
            TimeSpan.FromSeconds(60));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opener.OpenAsync(_sln, cts.Token));
    }
}
