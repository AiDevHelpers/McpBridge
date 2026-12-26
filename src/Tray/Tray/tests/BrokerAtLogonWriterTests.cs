using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class BrokerAtLogonWriterTests
{
    private sealed class RecordingRunner(int exitCode, string message) : IElevatedRunner
    {
        public List<(string Script, string[] Args)> Calls { get; } = [];

        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct)
        {
            Calls.Add((scriptPath, args));
            return Task.FromResult(new ElevatedResult(exitCode, message));
        }
    }

    [Fact]
    public async Task TurningItOnRunsTheWriterWithValueOne()
    {
        var runner = new RecordingRunner(0, "script output");
        var result = await new BrokerAtLogonWriter(runner).SetAsync(true, CancellationToken.None);

        var call = Assert.Single(runner.Calls);
        Assert.Equal(PackageScripts.SetBrokerAtLogon, call.Script);
        Assert.Equal(["-Value", "1"], call.Args);
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    public async Task TurningItOffRunsTheWriterWithValueZero()
    {
        var runner = new RecordingRunner(0, "script output");
        var result = await new BrokerAtLogonWriter(runner).SetAsync(false, CancellationToken.None);

        Assert.Equal(["-Value", "0"], Assert.Single(runner.Calls).Args);
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    public async Task ADeclinedPromptIsReportedAndNotShownAsSaved()
    {
        var result = await new BrokerAtLogonWriter(new RecordingRunner(1, "declined by the user")).SetAsync(true, CancellationToken.None);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("declined by the user", result.Message);
    }

    [Fact]
    public async Task AScriptFailureIsReportedWithItsExitCode()
    {
        var result = await new BrokerAtLogonWriter(new RecordingRunner(3, "could not write")).SetAsync(true, CancellationToken.None);

        Assert.Equal(3, result.ExitCode);
        Assert.Equal("could not write", result.Message);
    }
}
