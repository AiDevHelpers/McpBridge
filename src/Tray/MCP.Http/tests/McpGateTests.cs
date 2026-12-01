using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

public sealed class McpGateTests : IDisposable
{
    private const string Host = "127.0.0.1:5058";
    private const string Resource = "http://127.0.0.1:5058/mcp";
    private const string MetadataChallenge =
        "Bearer resource_metadata=\"http://127.0.0.1:5058/.well-known/oauth-protected-resource\", scope=\"mcp\"";

    private readonly string _path = Path.Combine(Path.GetTempPath(), "mcp-gate-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }

    private ClientTokenStore Store() => new(_path, new PassThroughProtector(), () => _now);

    private static GateRequest Req(string path, string? authorization = null, string host = Host, string? origin = null) =>
        new("http", host, path, origin, authorization);

    [Fact]
    public void NoTokenGets401WithMetadataPointer()
    {
        var decision = McpGate.Check(Req("/mcp"), Store());

        Assert.Equal(401, decision.Status);
        Assert.Equal(MetadataChallenge, decision.WwwAuthenticate);
        Assert.Null(decision.Grant);
    }

    [Fact]
    public void BadTokenGets401()
    {
        var decision = McpGate.Check(Req("/mcp", "Bearer not-a-token"), Store());

        Assert.Equal(401, decision.Status);
        Assert.Equal(MetadataChallenge, decision.WwwAuthenticate);
    }

    [Fact]
    public void NonBearerSchemeGets401()
    {
        var store = Store();
        var issued = store.Issue("claude-code", Resource);

        Assert.Equal(401, McpGate.Check(Req("/mcp", "Basic " + issued.AccessToken), store).Status);
        Assert.Equal(401, McpGate.Check(Req("/mcp", "Bearer "), store).Status);
    }

    [Fact]
    public void ValidTokenReachesMcp()
    {
        var store = Store();
        var issued = store.Issue("claude-code", Resource);

        var decision = McpGate.Check(Req("/mcp", "Bearer " + issued.AccessToken), store);

        Assert.Null(decision.Status);
        Assert.NotNull(decision.Grant);
        Assert.Equal("claude-code", decision.Grant!.ClientId);
    }

    [Fact]
    public void BearerSchemeIsCaseInsensitive()
    {
        var store = Store();
        var issued = store.Issue("claude-code", Resource);

        Assert.Null(McpGate.Check(Req("/mcp", "bearer " + issued.AccessToken), store).Status);
    }

    [Fact]
    public void RevokedGrantGets401OnNextRequest()
    {
        var store = Store();
        var issued = store.Issue("claude-code", Resource);
        var header = "Bearer " + issued.AccessToken;
        Assert.Null(McpGate.Check(Req("/mcp", header), store).Status);

        store.Revoke(issued.GrantId);

        Assert.Equal(401, McpGate.Check(Req("/mcp", header), store).Status);
    }

    [Fact]
    public void NoTokenNeededWhenBearerNotRequired()
    {
        var store = Store();

        Assert.Null(McpGate.Check(Req("/mcp"), store, requireBearer: false).Status);
        // Host and Origin still apply when the bearer check is off.
        Assert.Equal(421, McpGate.Check(Req("/mcp", null, "evil.com:5058"), store, requireBearer: false).Status);
        Assert.Equal(403, McpGate.Check(Req("/mcp", null, Host, "http://evil.com"), store, requireBearer: false).Status);
    }

    [Fact]
    public void McpSubpathIsGatedToo()
    {
        Assert.Equal(401, McpGate.Check(Req("/mcp/session"), Store()).Status);
    }

    [Fact]
    public void HealthzOpenWithoutToken()
    {
        Assert.Null(McpGate.Check(Req("/healthz"), Store()).Status);
    }

    [Fact]
    public void WellKnownOpenWithoutToken()
    {
        var store = Store();

        Assert.Null(McpGate.Check(Req("/.well-known/oauth-protected-resource"), store).Status);
        Assert.Null(McpGate.Check(Req("/.well-known/oauth-authorization-server"), store).Status);
    }

    [Fact]
    public void AuthEndpointsOpenWithoutToken()
    {
        var store = Store();

        Assert.Null(McpGate.Check(Req("/register"), store).Status);
        Assert.Null(McpGate.Check(Req("/authorize"), store).Status);
        Assert.Null(McpGate.Check(Req("/token"), store).Status);
    }

    [Fact]
    public void HostAndOriginCheckedBeforeBearer()
    {
        var store = Store();
        var issued = store.Issue("claude-code", Resource);
        var header = "Bearer " + issued.AccessToken;

        // A foreign Host is refused with 421 even with no token: it is never answered with the 401 challenge.
        Assert.Equal(421, McpGate.Check(Req("/mcp", null, "evil.com:5058"), store).Status);
        Assert.Equal(421, McpGate.Check(Req("/mcp", header, "evil.com:5058"), store).Status);
        // A browser Origin is refused with 403 even with a valid token.
        Assert.Equal(403, McpGate.Check(Req("/mcp", header, Host, "http://evil.com"), store).Status);
    }
}
