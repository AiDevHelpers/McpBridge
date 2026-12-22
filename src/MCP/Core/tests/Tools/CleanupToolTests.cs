using System.Reflection;
using System.Text.Json;
using AiDevHelpers.Helpers.SourceControlHelper;
using AiDevHelpers.MCP.Core.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>The cleanup scan and plan tools: they are registered, the scan shows owners and submodule state, and a plan returns a token only when something is left.</summary>
public sealed class CleanupToolTests
{
    [Theory]
    [InlineData("CleanupScan")]
    [InlineData("CleanupPlan")]
    public void CleanupToolIsRegistered(string method)
    {
        var found = typeof(SourceControlTools).GetMethod(method, BindingFlags.Public | BindingFlags.Static);

        Assert.NotNull(found);
        Assert.NotNull(found!.GetCustomAttribute<McpServerToolAttribute>());
    }

    [Fact]
    public void ScanReplyShowsOwnerAndSubmoduleState()
    {
        var scan = new CleanupScan([
            new WorktreeScan("C:/wt/a", "feat", false, false, false, true,
                [new SubmoduleState("ext/a", 1, false, "feat", 2, true, true)],
                Owner: "chat-1", OwnerActive: true, Prunable: true)]);

        using var doc = JsonDocument.Parse(SourceControlTools.CleanupScanReply(scan));
        var worktree = doc.RootElement.GetProperty("worktrees")[0];

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("chat-1", worktree.GetProperty("owner").GetString());
        Assert.True(worktree.GetProperty("owner_active").GetBoolean());
        Assert.True(worktree.GetProperty("prunable").GetBoolean());
        var submodule = worktree.GetProperty("submodules")[0];
        Assert.Equal(2, submodule.GetProperty("unpushed").GetInt32());
        Assert.True(submodule.GetProperty("pointer_mismatch").GetBoolean());
        Assert.True(submodule.GetProperty("on_worktree_branch").GetBoolean());
    }

    [Fact]
    public void PlanReplyReturnsATokenWhenSomethingIsLeft()
    {
        var outcome = new CleanupOutcome(new PendingSequence("tok-plan", [], "remove and delete"), []);

        using var doc = JsonDocument.Parse(SourceControlTools.CleanupPlanReply(outcome, "chat-9"));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("tok-plan", doc.RootElement.GetProperty("token").GetString());
        Assert.Equal(0, doc.RootElement.GetProperty("refusals").GetArrayLength());
        Assert.NotNull(SourceControlTools.OwnerRefusal("tok-plan", "another-chat"));
    }

    [Fact]
    public void PlanReplyHasNoTokenWhenEveryWorktreeIsRefused()
    {
        var outcome = new CleanupOutcome(null, [new CleanupRefusal("C:/wt/a", "owned by active chat 'chat-1'")]);

        using var doc = JsonDocument.Parse(SourceControlTools.CleanupPlanReply(outcome, "chat-9"));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(doc.RootElement.TryGetProperty("token", out _));
        var refusal = doc.RootElement.GetProperty("refusals")[0];
        Assert.Equal("C:/wt/a", refusal.GetProperty("target").GetString());
        Assert.Contains("active chat", refusal.GetProperty("reason").GetString());
    }
}
