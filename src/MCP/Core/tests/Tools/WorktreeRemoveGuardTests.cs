using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>git_plan worktree_remove refuses a worktree whose owning chat is a different, still-active chat. A chat may remove its own worktree.</summary>
public sealed class WorktreeRemoveGuardTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "remove-guard-" + Guid.NewGuid().ToString("N"));

    public WorktreeRemoveGuardTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string NewSession() => "session-" + Guid.NewGuid().ToString("N");

    [Fact]
    public void RefusedWhenAnotherActiveChatOwnsTheWorktree()
    {
        var owner = NewSession();
        var caller = NewSession();
        SourceControlTools.NoteChat(owner);
        var folder = Path.Combine(_root, "owned");
        SourceControlTools.Owners.Record(folder, owner);

        var reply = SourceControlTools.WorktreeRemoveOwnerRefusal([folder], caller);

        Assert.NotNull(reply);
        using var doc = JsonDocument.Parse(reply!);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("active chat", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void AllowedForTheOwningChatItself()
    {
        var owner = NewSession();
        SourceControlTools.NoteChat(owner);
        var folder = Path.Combine(_root, "own");
        SourceControlTools.Owners.Record(folder, owner);

        Assert.Null(SourceControlTools.WorktreeRemoveOwnerRefusal([folder], owner));
    }

    [Fact]
    public void AllowedWhenTheOwnerChatEnded()
    {
        var folder = Path.Combine(_root, "ended");
        SourceControlTools.Owners.Record(folder, NewSession());

        Assert.Null(SourceControlTools.WorktreeRemoveOwnerRefusal([folder], NewSession()));
    }

    [Fact]
    public void AllowedForAWorktreeWithNoRecordedOwner()
    {
        Assert.Null(SourceControlTools.WorktreeRemoveOwnerRefusal([Path.Combine(_root, "none")], NewSession()));
    }

    [Fact]
    public void RefusedWhenAnyPathInTheListIsOwnedByAnotherActiveChat()
    {
        var owner = NewSession();
        SourceControlTools.NoteChat(owner);
        var mine = Path.Combine(_root, "mine");
        var theirs = Path.Combine(_root, "theirs");
        var caller = NewSession();
        SourceControlTools.Owners.Record(mine, caller);
        SourceControlTools.Owners.Record(theirs, owner);

        Assert.NotNull(SourceControlTools.WorktreeRemoveOwnerRefusal([mine, theirs], caller));
    }

    [Fact]
    public void AllowedOnceTheOwnerSessionHasEnded()
    {
        var owner = NewSession();
        SourceControlTools.NoteChat(owner);
        var folder = Path.Combine(_root, "closed");
        SourceControlTools.Owners.Record(folder, owner);
        Assert.NotNull(SourceControlTools.WorktreeRemoveOwnerRefusal([folder], NewSession()));

        SourceControlTools.ForgetChat(owner);

        Assert.Null(SourceControlTools.WorktreeRemoveOwnerRefusal([folder], NewSession()));
    }
}
