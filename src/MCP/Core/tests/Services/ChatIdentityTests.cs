using System.Text;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ActiveChatsTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void AChatIsActiveFromItsFirstCallUntilItEndsOrIdles()
    {
        var clock = new Clock();
        using var chats = new ActiveChats(TimeSpan.FromMinutes(30), clock);
        var changes = 0;
        chats.Changed += () => changes++;

        chats.Touch("s1", null);
        Assert.Empty(chats.Folders);

        chats.Touch("s1", @"C:\work\a");
        chats.Touch("s2", @"C:\work\a");
        Assert.Equal([@"C:\work\a"], chats.Folders);
        Assert.Equal(1, changes);

        chats.End("s1");
        Assert.Equal([@"C:\work\a"], chats.Folders);

        clock.Now += TimeSpan.FromMinutes(31);
        chats.Expire();
        Assert.Empty(chats.Folders);
        Assert.Equal(2, changes);

        chats.Touch("s2", @"C:\work\b");
        Assert.Equal([@"C:\work\b"], chats.Folders);
    }

    [Fact]
    public void TheFolderHeaderCountsWithoutAChatId()
    {
        var folder = Path.GetTempPath().TrimEnd('\\');
        var header = Convert.ToBase64String(Encoding.UTF8.GetBytes(folder));

        Assert.Equal(folder, ChatRequest.FolderFromHeader(header));
        Assert.Null(ChatRequest.FolderFromHeader(Convert.ToBase64String(Encoding.UTF8.GetBytes(@"\\server\share"))));
        Assert.Null(ChatRequest.FolderFromHeader(null));
    }
}

public sealed class ChatIdentityTests : IDisposable
{
    private const string Session = "715174b5-79bd-4433-8788-953a203ae811";

    private readonly string _dir = Directory.CreateTempSubdirectory("chat-identity-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Encoded(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void ARequestsHeadersNameTheChatAndItsFolder()
    {
        var chat = ChatRequest.FromHeaders(Session, Encoded(_dir));

        Assert.Equal(Session, chat!.SessionId);
        Assert.Equal(_dir, chat.Folder);
    }

    [Theory]
    [InlineData(null, "x")]
    [InlineData("../../etc", null)]
    [InlineData(Session, "not-base64!")]
    [InlineData(Session, null)]
    public void AnythingElseIsNoChat(string? session, string? folder) => Assert.Null(ChatRequest.FromHeaders(session, folder));

    [Fact]
    public void TheCallerIsTheRequestingChatWithItsWorktreeAndBranch()
    {
        var git = Directory.CreateDirectory(Path.Combine(_dir, ".git")).FullName;
        File.WriteAllText(Path.Combine(git, "HEAD"), "ref: refs/heads/feat/x\n");
        var identity = new CallerIdentity(() => null, () => null, () => null, () => new ChatRequestInfo(Session, _dir));

        var caller = identity.Current;

        Assert.Equal(Session, caller.Id);
        Assert.Equal(_dir, caller.Worktree);
        Assert.Equal("feat/x", caller.Branch);
    }

    [Fact]
    public void AWorktreesBranchIsReadThroughItsGitFile()
    {
        var gitDir = Directory.CreateDirectory(Path.Combine(_dir, "store")).FullName;
        File.WriteAllText(Path.Combine(gitDir, "HEAD"), "ref: refs/heads/feat/y\n");
        var tree = Directory.CreateDirectory(Path.Combine(_dir, "tree")).FullName;
        File.WriteAllText(Path.Combine(tree, ".git"), "gitdir: " + gitDir);

        Assert.Equal("feat/y", ChatFacts.Branch(tree));
    }

    [Fact]
    public void TheTitleComesFromTheChatsTranscriptFolder()
    {
        var project = ChatFacts.ProjectDirectory(_dir, @"C:\home");

        Assert.Equal(Path.Combine(@"C:\home", ".claude", "projects"), Path.GetDirectoryName(project));
        Assert.DoesNotContain(Path.GetFileName(project), c => !char.IsAsciiLetterOrDigit(c) && c != '-');

        var actual = Directory.CreateDirectory(ChatFacts.ProjectDirectory(_dir, _dir)).FullName;
        File.WriteAllText(Path.Combine(actual, Session + ".jsonl"), "{\"type\":\"custom-title\",\"customTitle\":\"Plan work\"}\n");

        Assert.Equal("Plan work", ChatFacts.Title(_dir, Session, _dir));
    }
}
