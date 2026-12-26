using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class DevLoopToolsTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(Timeout = 60000)]
    public async Task Lint_fix_on_a_missing_folder_fails()
    {
        var result = Parse(await LintTools.LintFix(Path.Combine(Path.GetTempPath(), "devloop-missing-" + Guid.NewGuid())));

        Assert.False(result.GetProperty("ok").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task Run_tests_on_a_missing_folder_fails()
    {
        var result = Parse(await TestingTools.RunTests(Path.Combine(Path.GetTempPath(), "devloop-missing-" + Guid.NewGuid())));

        Assert.False(result.GetProperty("ok").GetBoolean());
    }
}

