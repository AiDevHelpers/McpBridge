using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>The second-worktree hold in git_plan: a chat with an open worktree gets a reply naming it, and no token, until the person approves in chat.</summary>
public sealed class WorktreeSecondHoldTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "second-hold-" + Guid.NewGuid().ToString("N"));

    public WorktreeSecondHoldTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string NewSession() => "session-" + Guid.NewGuid().ToString("N");

    [Fact]
    public void HeldWhenTheChatAlreadyHasAnOpenWorktree()
    {
        var session = NewSession();
        var folder = Path.Combine(_root, "first");
        Directory.CreateDirectory(folder);
        SourceControlTools.Owners.Record(folder, session);

        var reply = SourceControlTools.SecondWorktreeRefusalReply(session, approved: false);

        Assert.NotNull(reply);
        using var doc = JsonDocument.Parse(reply!);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("needs_chat_approval").GetBoolean());
        Assert.Equal(Path.GetFullPath(folder), doc.RootElement.GetProperty("existing_worktree").GetString());
        Assert.Contains("secondWorktreeApproved", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void ProceedsWhenThePersonApprovedInChat()
    {
        var session = NewSession();
        var folder = Path.Combine(_root, "approved");
        Directory.CreateDirectory(folder);
        SourceControlTools.Owners.Record(folder, session);

        Assert.Null(SourceControlTools.SecondWorktreeRefusalReply(session, approved: true));
    }

    [Fact]
    public void ProceedsForAChatWithNoOpenWorktree()
    {
        var folder = Path.Combine(_root, "other");
        Directory.CreateDirectory(folder);
        SourceControlTools.Owners.Record(folder, NewSession());

        Assert.Null(SourceControlTools.SecondWorktreeRefusalReply(NewSession(), approved: false));
    }

    [Fact]
    public void ProceedsWhenTheOldWorktreeFolderIsGone()
    {
        var session = NewSession();
        SourceControlTools.Owners.Record(Path.Combine(_root, "gone"), session);

        Assert.Null(SourceControlTools.SecondWorktreeRefusalReply(session, approved: false));
    }

    [Fact]
    public void ProceedsWithoutAChatIdentity()
    {
        Assert.Null(SourceControlTools.SecondWorktreeRefusalReply(null, approved: false));
    }
}
