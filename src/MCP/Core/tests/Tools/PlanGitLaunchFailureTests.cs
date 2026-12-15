using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>A git call that cannot start returns an error result, not an unhandled exception the client sees as a bare failure.</summary>
public sealed class PlanGitLaunchFailureTests
{
    [Fact]
    public async Task GitThatCannotStart_ReturnsAnErrorResult()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-such-repo-" + Guid.NewGuid().ToString("N"));

        var json = await SourceControlTools.PlanGit(missing, "commit", message: "x");

        Assert.False(JsonDocument.Parse(json).RootElement.GetProperty("ok").GetBoolean());
    }
}
