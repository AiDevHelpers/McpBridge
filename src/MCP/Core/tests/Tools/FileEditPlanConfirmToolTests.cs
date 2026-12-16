using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>file_edit plans and writes nothing; file_edit_confirm applies the token. Written before the tool split.</summary>
public sealed class FileEditPlanConfirmToolTests : IDisposable
{
    private readonly string _root = Path.Combine(@"F:\scratch", "mcp-plan-" + Guid.NewGuid().ToString("N"));

    public FileEditPlanConfirmToolTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "a.txt"), "alpha beta");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task file_edit_plans_without_writing_and_confirm_applies_the_token()
    {
        var planned = JsonDocument.Parse(await FileEditTools.FileEdit(
            editAction: "apply", filePath: "a.txt", oldText: "alpha", newText: "ALPHA", reason: "test", root: _root));

        Assert.True(planned.RootElement.GetProperty("ok").GetBoolean());
        var token = planned.RootElement.GetProperty("token").GetString();
        Assert.False(string.IsNullOrEmpty(token));
        Assert.Equal("alpha beta", File.ReadAllText(Path.Combine(_root, "a.txt")));

        var applied = JsonDocument.Parse(await FileEditConfirmTools.FileEditConfirm(token!, reason: "test", root: _root));

        Assert.True(applied.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("ALPHA beta", File.ReadAllText(Path.Combine(_root, "a.txt")));
    }

    [Fact]
    public async Task file_edit_confirm_refuses_a_token_presented_under_another_root()
    {
        var planned = JsonDocument.Parse(await FileEditTools.FileEdit(
            editAction: "apply", filePath: "a.txt", oldText: "alpha", newText: "ALPHA", reason: "test", root: _root));
        var token = planned.RootElement.GetProperty("token").GetString()!;
        var otherRoot = Path.Combine(@"F:\scratch", "mcp-plan-other-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(otherRoot);
        try
        {
            var applied = JsonDocument.Parse(await FileEditConfirmTools.FileEditConfirm(token, reason: "test", root: otherRoot));

            Assert.False(applied.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("alpha beta", File.ReadAllText(Path.Combine(_root, "a.txt")));
        }
        finally
        {
            Directory.Delete(otherRoot, true);
        }
    }

    [Fact]
    public async Task file_edit_confirm_refuses_a_reused_token()
    {
        var planned = JsonDocument.Parse(await FileEditTools.FileEdit(
            editAction: "apply", filePath: "a.txt", oldText: "alpha", newText: "ALPHA", reason: "test", root: _root));
        var token = planned.RootElement.GetProperty("token").GetString()!;
        _ = await FileEditConfirmTools.FileEditConfirm(token, reason: "test", root: _root);

        var again = JsonDocument.Parse(await FileEditConfirmTools.FileEditConfirm(token, reason: "test", root: _root));

        Assert.False(again.RootElement.GetProperty("ok").GetBoolean());
    }
}
