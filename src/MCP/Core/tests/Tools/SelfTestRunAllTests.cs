using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>self_test_run_all returns at once with a run id; self_test_status reports the result later (no client timeout).</summary>
public sealed class SelfTestRunAllTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("selftest-root-").FullName;
    private readonly Func<string, CancellationToken, Task<string>> _original = SelfTestTools.SuiteRunner;

    public SelfTestRunAllTests()
    {
        File.WriteAllText(Path.Combine(_root, "AiDevHelpers.slnx"), "<Solution />");
    }

    public void Dispose()
    {
        SelfTestTools.SuiteRunner = _original;
        Directory.Delete(_root, recursive: true);
    }

    [Fact(Timeout = 60000)]
    public async Task Run_all_returns_a_run_id_before_the_suite_finishes_and_status_reports_the_result()
    {
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        SelfTestTools.SuiteRunner = (_, _) => release.Task;

        var started = JsonDocument.Parse(SelfTestTools.SelfTestRunAll(_root)).RootElement;
        Assert.True(started.GetProperty("ok").GetBoolean());
        Assert.Equal("running", started.GetProperty("state").GetString());
        var runId = started.GetProperty("run_id").GetString()!;

        var running = JsonDocument.Parse(SelfTestTools.SelfTestStatus(runId)).RootElement;
        Assert.Equal("running", running.GetProperty("state").GetString());

        release.SetResult("""{"ok":true,"passed":true}""");

        JsonElement done = default;
        for (var i = 0; i < 250; i++)
        {
            done = JsonDocument.Parse(SelfTestTools.SelfTestStatus(runId)).RootElement;
            if (done.GetProperty("state").GetString() == "done")
            {
                break;
            }

            await Task.Delay(20);
        }

        Assert.Equal("done", done.GetProperty("state").GetString());
        Assert.True(done.GetProperty("result").GetProperty("passed").GetBoolean());

        var again = JsonDocument.Parse(SelfTestTools.SelfTestStatus(runId)).RootElement;
        Assert.False(again.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Status_of_an_unknown_run_is_an_error()
    {
        var json = JsonDocument.Parse(SelfTestTools.SelfTestStatus("no-such-run")).RootElement;

        Assert.False(json.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Run_all_refuses_a_folder_without_the_solution()
    {
        var empty = Directory.CreateTempSubdirectory("selftest-empty-").FullName;
        try
        {
            var json = JsonDocument.Parse(SelfTestTools.SelfTestRunAll(empty)).RootElement;

            Assert.False(json.GetProperty("ok").GetBoolean());
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }
}
