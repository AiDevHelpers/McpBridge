using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

// The client admin pipe: the tray lists the registered MCP clients and revokes one. The MCP server answers; the wire format is shared.
public sealed class ClientAdminWireTests
{
    private static readonly DateTime Registered = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Used = new(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void ListRepliesRoundTrip()
    {
        var clients = new[]
        {
            new ClientSummary("id-1", "Claude Code", Registered, Used),
            new ClientSummary("id-2", "Other", Registered, null),
        };

        var got = ClientAdminWire.DecodeListReply(ClientAdminWire.EncodeListReply(clients));

        Assert.NotNull(got);
        Assert.Equal(2, got!.Count);
        Assert.Equal("Claude Code", got[0].ClientName);
        Assert.Equal(Used, got[0].LastUsedUtc);
        Assert.Null(got[1].LastUsedUtc);
    }

    [Fact]
    public void RevokeRequestAndReplyRoundTrip()
    {
        var request = ClientAdminWire.EncodeRevokeRequest("id-1");

        Assert.Equal("id-1", ClientAdminWire.DecodeRevokeRequest(request));
        Assert.True(ClientAdminWire.DecodeRevokeReply(ClientAdminWire.EncodeRevokeReply(true)));
        Assert.False(ClientAdminWire.DecodeRevokeReply(ClientAdminWire.EncodeRevokeReply(false)));
    }

    [Fact]
    public void ConnectReplyCarriesAlwaysAllow()
    {
        var always = ClientConnectWire.DecodeReply(ClientConnectWire.Encode(new ClientConnectReply("n", "d", true, AlwaysAllow: true)));
        var once = ClientConnectWire.DecodeReply(ClientConnectWire.Encode(new ClientConnectReply("n", "d", true)));

        Assert.NotNull(always);
        Assert.True(always!.AlwaysAllow);
        Assert.False(once!.AlwaysAllow);
    }

    [Fact]
    public void ListRequestIsRecognised()
    {
        Assert.Equal(ClientAdminWire.ListKind, ClientAdminWire.KindOf(ClientAdminWire.EncodeListRequest()));
        Assert.Equal(ClientAdminWire.RevokeKind, ClientAdminWire.KindOf(ClientAdminWire.EncodeRevokeRequest("id-1")));
    }

    [Fact]
    public void UnknownKindAndOtherVersionAreRefused()
    {
        Assert.Null(ClientAdminWire.KindOf("{\"v\":1,\"kind\":\"bogus\"}"));
        Assert.Null(ClientAdminWire.DecodeListReply("{\"v\":2,\"kind\":\"clients-list-reply\",\"clients\":[]}"));
        Assert.Null(ClientAdminWire.DecodeRevokeRequest("{\"v\":1,\"kind\":\"clients-list\"}"));
        Assert.Null(ClientAdminWire.DecodeRevokeRequest("not json"));
    }
}
