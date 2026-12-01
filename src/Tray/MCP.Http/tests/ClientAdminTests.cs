using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

// The client admin side: the tray lists the registered clients and revokes one. Revoking takes the client's tokens and its record.
public sealed class ClientAdminTests : IDisposable
{
    private const string Resource = "http://127.0.0.1:5058/mcp";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "client-admin-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private (ClientAdmin Admin, ClientRegistry Registry, ClientTokenStore Tokens) Build()
    {
        var registry = new ClientRegistry(Path.Combine(_folder, "registry.json"), new PassThroughProtector(), () => _now);
        var tokens = new ClientTokenStore(Path.Combine(_folder, "tokens.json"), new PassThroughProtector(), () => new DateTimeOffset(_now));
        return (new ClientAdmin(registry, tokens), registry, tokens);
    }

    [Fact]
    public void RevokeRemovesClient()
    {
        var (admin, registry, tokens) = Build();
        var client = registry.Register("Claude Code", new[] { "http://localhost:3118/callback" })!;
        var issued = tokens.Issue(client.ClientId, Resource);

        Assert.True(admin.Revoke(client.ClientId));

        Assert.Null(registry.Find(client.ClientId));
        Assert.False(tokens.TryVerifyAccess(issued.AccessToken, out _));
        Assert.False(admin.Revoke(client.ClientId)); // a second revoke finds nothing
    }

    [Fact]
    public void RevokeClosesSessions()
    {
        var (admin, registry, tokens) = Build();
        var client = registry.Register("Claude Code", new[] { "http://localhost:3118/callback" })!;
        var issued = tokens.Issue(client.ClientId, Resource);
        var header = "Bearer " + issued.AccessToken;
        Assert.Null(McpGate.Check(new GateRequest("http", "127.0.0.1:5058", "/mcp", null, header), tokens).Status);

        admin.Revoke(client.ClientId);

        // The very next request with the old token is refused: a live session cannot keep using it.
        Assert.Equal(401, McpGate.Check(new GateRequest("http", "127.0.0.1:5058", "/mcp", null, header), tokens).Status);
    }

    [Fact]
    public void ListShowsLastUsed()
    {
        var (admin, registry, tokens) = Build();
        var used = registry.Register("Used", new[] { "http://localhost:3118/callback" })!;
        var unused = registry.Register("Unused", new[] { "http://localhost:3119/callback" })!;
        var when = new DateTime(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc);
        registry.RecordUse(used.ClientId, when);

        var listed = admin.List();

        Assert.Equal(2, listed.Count);
        Assert.Equal(when, listed.Single(c => c.ClientId == used.ClientId).LastUsedUtc);
        Assert.Null(listed.Single(c => c.ClientId == unused.ClientId).LastUsedUtc);
    }

    [Fact]
    public void AnswersTheListAndRevokeRequestsOnly()
    {
        var (admin, registry, _) = Build();
        var client = registry.Register("Claude Code", new[] { "http://localhost:3118/callback" })!;

        var list = admin.Answer(ClientAdminWire.EncodeListRequest());
        Assert.NotNull(list);
        Assert.Single(ClientAdminWire.DecodeListReply(list!)!);

        var revoke = admin.Answer(ClientAdminWire.EncodeRevokeRequest(client.ClientId));
        Assert.True(ClientAdminWire.DecodeRevokeReply(revoke!));

        Assert.Null(admin.Answer("{\"v\":1,\"kind\":\"bogus\"}"));
        Assert.Null(admin.Answer("not json"));
    }
}
