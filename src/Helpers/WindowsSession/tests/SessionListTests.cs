using System.Runtime.Versioning;
using AiDevHelpers.Helpers.WindowsSession;
using Xunit;

namespace AiDevHelpers.Helpers.WindowsSession.Tests;

[SupportedOSPlatform("windows")]
public sealed class SessionListTests
{
    private const int Active = 0;
    private const int Connected = 1;
    private const int Disconnected = 4;
    private const int Listen = 2;

    [Fact]
    public void ActiveAndDisconnectedSessionsWithAUserAreLoggedOn()
    {
        var entries = new[]
        {
            new SessionEntry(1, Active, HasUser: true),
            new SessionEntry(2, Disconnected, HasUser: true),
        };

        Assert.Equal([1u, 2u], SessionFilter.LoggedOn(entries).Select(e => e.SessionId));
    }

    [Fact]
    public void SessionsWithNoUserOrOtherStatesAreNotLoggedOn()
    {
        var entries = new[]
        {
            new SessionEntry(0, Listen, HasUser: false),
            new SessionEntry(3, Active, HasUser: false),
            new SessionEntry(4, Connected, HasUser: true),
        };

        Assert.Empty(SessionFilter.LoggedOn(entries));
    }

    [Fact]
    public void ListSessionsReturnsEntriesOnWindows()
    {
        // Enumerating sessions needs no privilege. The test process always has at least session 0.
        var entries = SessionFilter.ListSessions();

        Assert.NotEmpty(entries);
    }
}
