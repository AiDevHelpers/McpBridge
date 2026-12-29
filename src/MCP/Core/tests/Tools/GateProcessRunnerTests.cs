using AiDevHelpers.Helpers.GateHelper;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class GateProcessRunnerTests
{
    [Fact]
    public async Task AFullExePathGetsItsArgumentsLiterallyWithoutCmd()
    {
        var pwsh = Environment.GetEnvironmentVariable("PATH")!
            .Split(Path.PathSeparator)
            .Select(folder => Path.Combine(folder, "pwsh.exe"))
            .First(File.Exists);
        string[] literal = ["%PATH%", "a&b", "c^d", "e f"];
        var step = new GateStep("echo", pwsh, ["-NoProfile", "-CommandWithArgs", "$args", .. literal]);

        var (exit, output) = await new GateProcessRunner().RunAsync(step, Path.GetTempPath());

        Assert.Equal(0, exit);
        Assert.Equal(literal, output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray());
    }
}
