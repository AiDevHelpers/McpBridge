using System.Diagnostics;
using Xunit;

namespace AiDevHelpers.Common.Tests;

public sealed class ProcessStopperTests : IDisposable
{
    private readonly string _log = Path.Combine(ScratchRoot, "process-stops-" + Guid.NewGuid().ToString("N") + ".log");

    private static string ScratchRoot => Directory.CreateDirectory(Path.Combine(Directory.Exists(@"F:\") ? @"F:\scratch" : Path.GetTempPath(), "process-stopper-tests")).FullName;

    public ProcessStopperTests() => ProcessStopper.LogPath = _log;

    public void Dispose()
    {
        ProcessStopper.LogPath = ProcessStopper.DefaultLogPath;
        File.Delete(_log);
    }

    [Fact]
    public void Kill_stops_the_process_and_logs_one_line_with_reason_and_caller()
    {
        using var child = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1 >nul")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        var pid = child.Id;

        ProcessStopper.Kill(child, "test reason");

        Assert.True(child.WaitForExit(10000));
        var lines = File.ReadAllLines(_log);
        Assert.Single(lines);
        Assert.Contains("test reason", lines[0]);
        Assert.Contains(pid.ToString(), lines[0]);
        Assert.Contains("Kill_stops_the_process_and_logs_one_line_with_reason_and_caller", lines[0]);
    }

    [Fact]
    public void Record_logs_an_action_that_has_no_process_to_kill()
    {
        ProcessStopper.Record("application exit", "state closing", "CallerForTest");

        var lines = File.ReadAllLines(_log);
        Assert.Single(lines);
        Assert.Contains("application exit", lines[0]);
        Assert.Contains("state closing", lines[0]);
        Assert.Contains("CallerForTest", lines[0]);
    }
}



