using System.Diagnostics;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

public sealed class StdoutIsOnlyJsonRpcTests
{
    [Fact]
    public async Task EveryStdoutLineIsAJsonRpcMessageEvenWhenTheServerIsDown()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "AiDevHelpers.MCP.Shim.exe");
        var info = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.Environment["AIDEVHELPERS_MCP_URL"] = "http://127.0.0.1:1";
        using var process = Process.Start(info)!;
        _ = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
        await process.StandardInput.FlushAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var first = await process.StandardOutput.ReadLineAsync(timeout.Token);
        process.StandardInput.Close();
        var rest = await process.StandardOutput.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);

        var lines = new[] { first }.Concat(rest.Split('\n')).Select(l => l?.Trim()).Where(l => !string.IsNullOrEmpty(l)).ToList();
        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.StartsWith("{", l));
    }

    [Fact]
    public async Task ShimLogLinesGoToStderrAndNeverToStdout()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "AiDevHelpers.MCP.Shim.exe");
        var info = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.Environment["AIDEVHELPERS_MCP_URL"] = "http://127.0.0.1:1";
        using var process = Process.Start(info)!;
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
        await process.StandardInput.FlushAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        process.StandardInput.Close();
        var stdout = await process.StandardOutput.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        var stderr = await stderrTask;

        Assert.Contains("start pid=", stderr);
        Assert.DoesNotContain("start pid=", stdout);
    }
}
