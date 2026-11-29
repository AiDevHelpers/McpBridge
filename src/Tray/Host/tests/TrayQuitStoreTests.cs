using AiDevHelpers.Tray.Contracts;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class TrayQuitStoreTests : IDisposable
{
    private const string Sid = "S-1-5-21-100-200-300-1001";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "quit-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void QuitCoversThatSession()
    {
        var store = new TrayQuitStore(_dir);

        store.Quit(Sid, 2);

        Assert.True(store.IsQuit(Sid, 2));
    }

    [Fact]
    public void QuitDoesNotCoverAnotherSessionOrUser()
    {
        var store = new TrayQuitStore(_dir);
        store.Quit(Sid, 2);

        Assert.False(store.IsQuit(Sid, 3));
        Assert.False(store.IsQuit("S-1-5-21-100-200-300-2002", 2));
    }

    [Fact]
    public void StartedClearsTheQuit()
    {
        var store = new TrayQuitStore(_dir);
        store.Quit(Sid, 2);

        TrayPipeHandler.Handle(store, TrayMessage.Format(TrayVerb.Started, Sid, 2), Sid, 2);

        Assert.False(store.IsQuit(Sid, 2));
    }

    [Fact]
    public void SessionsThatAreNoLongerLoggedOnLoseTheirQuit()
    {
        var store = new TrayQuitStore(_dir);
        store.Quit(Sid, 2);

        store.ForgetSessionsNotIn([5]);

        Assert.False(store.IsQuit(Sid, 2));
    }

    [Fact]
    public void AQuitForAnotherSessionIsKeptWhenThatSessionIsLoggedOn()
    {
        var store = new TrayQuitStore(_dir);
        store.Quit(Sid, 2);

        store.ForgetSessionsNotIn([2]);

        Assert.True(store.IsQuit(Sid, 2));
    }

    [Fact]
    public void CorruptRecordIsIgnored()
    {
        var store = new TrayQuitStore(_dir);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, Sid + ".json"), "{ not json");

        Assert.False(store.IsQuit(Sid, 2));
    }

    [Fact]
    public void HandlerUsesTheCallersIdentityNotTheMessageBody()
    {
        var store = new TrayQuitStore(_dir);

        // The body claims another user and session; the pipe reports the real caller, which is what gets recorded.
        TrayPipeHandler.Handle(store, TrayMessage.Format(TrayVerb.Quit, "S-1-5-21-9-9-9-9", 9), Sid, 2);

        Assert.True(store.IsQuit(Sid, 2));
        Assert.False(store.IsQuit("S-1-5-21-9-9-9-9", 9));
    }

    [Fact]
    public void UnknownMessageChangesNothing()
    {
        var store = new TrayQuitStore(_dir);

        TrayPipeHandler.Handle(store, "shutdown everything", Sid, 2);

        Assert.False(store.IsQuit(Sid, 2));
    }
}
