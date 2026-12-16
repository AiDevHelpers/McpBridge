using System.Net;
using AiDevHelpers.MCP.Http;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

// A session's timer owner key (from the shim's X-Timer-Owner header) is recorded per session and trusted only with auth on and a loopback peer.
public sealed class SessionOwnersTests
{
    [Fact]
    public void ARecordedSessionReturnsItsOwnerKey()
    {
        var owners = new SessionOwners();

        owners.Record("s1", "abc");

        Assert.Equal("abc", owners.OwnerOf("s1"));
    }

    [Fact]
    public void AnUnknownSessionHasNoOwnerKey()
    {
        Assert.Null(new SessionOwners().OwnerOf("missing"));
    }

    [Fact]
    public void ForgettingOneSessionKeepsAnotherSessionWithTheSameKey()
    {
        var owners = new SessionOwners();
        owners.Record("old", "abc");
        owners.Record("new", "abc");

        owners.Forget("old");

        Assert.Null(owners.OwnerOf("old"));
        Assert.Equal("abc", owners.OwnerOf("new"));
    }

    [Fact]
    public void TheHeaderIsTrustedOnlyWithAuthOnAndALoopbackPeer()
    {
        Assert.True(SessionOwners.Trusted("abc", requireAuth: true, IPAddress.Loopback));
        Assert.True(SessionOwners.Trusted("abc", requireAuth: true, IPAddress.IPv6Loopback));
        Assert.False(SessionOwners.Trusted("abc", requireAuth: false, IPAddress.Loopback));
        Assert.False(SessionOwners.Trusted("abc", requireAuth: true, IPAddress.Parse("192.168.1.10")));
        Assert.False(SessionOwners.Trusted(null, requireAuth: true, IPAddress.Loopback));
        Assert.False(SessionOwners.Trusted("", requireAuth: true, IPAddress.Loopback));
        Assert.False(SessionOwners.Trusted("abc", requireAuth: true, null));
    }
}
