using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Protocol;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class CallToolStagesTests
{
    [Fact]
    public void TheStagesRunInThePinnedOrder()
    {
        // Server control and policy refuse first; the toolset lock must run before routing and before the file_edit root is injected;
        // approval reads the injected root; the tool runs; then a failed reply is marked, and warnings, plan tokens and token-budget fitting shape the result.
        Assert.Equal(
            ["server-control", "policy", "token-ownership", "toolset-lock", "toolset-routing", "file-edit-root", "approval", "tool", "error-flag", "lock-warnings", "plan-ownership", "format"],
            CallToolStages.Names);
    }

    [Theory]
    [InlineData("""{"ok":false,"error":"no"}""", true)]
    [InlineData("""{"ok":true}""", false)]
    [InlineData("""{"ok":true,"results":[{"ok":false}]}""", false)]
    [InlineData("""{"count":0}""", false)]
    [InlineData("""[{"ok":false}]""", false)]
    [InlineData("plain text with \"ok\":false in it", false)]
    [InlineData("{ not json", false)]
    public void AReplyThatSaysNotOkIsMarkedAsAnError(string text, bool error)
    {
        var result = new CallToolResult { Content = [new TextContentBlock { Text = text }] };

        CallToolStages.FlagError(result);

        Assert.Equal(error, result.IsError == true);
    }

    [Theory]
    [InlineData("workload_check", """{"ok":false,"missing":["maui"]}""", false)]
    [InlineData("project_audit", """{"ok":false,"findings":[]}""", false)]
    [InlineData("config_resolve", """{"ok":false,"kind":"AppSettings","path":"x","error":"not found"}""", false)]
    [InlineData("bookmark_remove", """{"ok":false,"removed":false}""", false)]
    [InlineData("workload_check", """{"ok":false,"error":"boom"}""", true)]
    [InlineData("config_resolve", """{"ok":false,"error":"unknown kind"}""", true)]
    [InlineData("git_status", """{"ok":false,"findings":[]}""", true)]
    public void ANegativeAnswerIsNotAnError(string tool, string text, bool error)
    {
        var result = new CallToolResult { Content = [new TextContentBlock { Text = text }] };

        CallToolStages.FlagError(result, tool);

        Assert.Equal(error, result.IsError == true);
    }

    [Fact]
    public void AnErrorStaysAnError()
    {
        var result = new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = """{"ok":true}""" }] };

        CallToolStages.FlagError(result);

        Assert.True(result.IsError);
    }
}

public sealed class ReasonSchemaTests
{
    private static string DescriptionFor(string tool, string? declared)
    {
        var properties = declared is null ? "{}" : System.Text.Json.JsonSerializer.Serialize(new { reason = new { type = "string", description = declared } });
        var result = new ListToolsResult
        {
            Tools = [new Tool { Name = tool, InputSchema = System.Text.Json.JsonDocument.Parse($$"""{"type":"object","properties":{{properties}}}""").RootElement.Clone() }],
        };

        ToolPolicyFilter.AddReasonSchema(result);

        return result.Tools[0].InputSchema.GetProperty("properties").GetProperty("reason").GetProperty("description").GetString()!;
    }

    [Theory]
    [InlineData("git_status", null)]
    [InlineData("fix_code", ApprovalGate.ReasonDescription)]
    public void AToolThatDoesNotAlwaysAskSaysWhenTheReasonIsNeeded(string tool, string? declared) =>
        Assert.Equal(ApprovalGate.OptionalReasonDescription, DescriptionFor(tool, declared));

    [Fact]
    public void AToolThatAlwaysAsksSaysTheReasonIsRequired() =>
        Assert.Equal(ApprovalGate.ReasonDescription, DescriptionFor("tool_install", ApprovalGate.ReasonDescription));

    [Fact]
    public void AToolsOwnReasonTextIsKept() => Assert.Equal("Why the plan changed", DescriptionFor("plan", "Why the plan changed"));
}
