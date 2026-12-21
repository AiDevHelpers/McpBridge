using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

// The endpoints in-process: the real PKCE flow from register to a token the gate accepts, with the tray answered by a fake channel.
public sealed class OAuthEndpointsTests : IDisposable
{
    private const string Base = "http://127.0.0.1:5058";
    private const string Resource = Base + "/mcp";
    private const string Redirect = "http://localhost:3118/callback";
    private const string State = "st123";

    // RFC 7636 appendix B example pair.
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    private const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "oauth-endpoints-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime _now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public OAuthEndpointsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private (OAuthEndpoints Endpoints, ClientTokenStore Tokens) Build(bool approve, string registryFile = "registry.json")
    {
        var registry = new ClientRegistry(Path.Combine(_folder, registryFile), new PassThroughProtector(), () => _now);
        var tokens = new ClientTokenStore(Path.Combine(_folder, "tokens.json"), new PassThroughProtector(), () => new DateTimeOffset(_now));
        var codes = new AuthCodeStore(() => new DateTimeOffset(_now));
        var approver = new ClientConnectApprover(new ReplyingChannel(approve), () => _now);
        return (new OAuthEndpoints(registry, codes, tokens, approver), tokens);
    }

    private static string RegisterBody(string redirect) =>
        "{\"client_name\":\"Claude Code\",\"redirect_uris\":[\"" + redirect + "\"]}";

    private static async Task<string> RegisterClientAsync(OAuthEndpoints endpoints)
    {
        var result = await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody(Redirect));
        Assert.Equal(201, result.Status);
        return JsonDocument.Parse(result.Body!).RootElement.GetProperty("client_id").GetString()!;
    }

    private static Dictionary<string, string> AuthorizeQuery(string clientId) => new()
    {
        ["response_type"] = "code",
        ["client_id"] = clientId,
        ["redirect_uri"] = Redirect,
        ["state"] = State,
        ["code_challenge"] = Challenge,
        ["code_challenge_method"] = "S256",
        ["resource"] = Resource,
    };

    private static string Form(params (string Key, string Value)[] pairs) =>
        string.Join("&", pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));

    private static string Param(string location, string name)
    {
        foreach (var pair in new Uri(location).Query.TrimStart('?').Split('&'))
        {
            var parts = pair.Split('=', 2);
            if (parts[0] == name)
            {
                return Uri.UnescapeDataString(parts[1]);
            }
        }

        return "";
    }

    /// <summary>Answers every request with the given decision, echoing its nonce and digest.</summary>
    private sealed class ReplyingChannel(bool approve) : IClientConnectChannel
    {
        public Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct) =>
            Task.FromResult<ClientConnectReply?>(new ClientConnectReply(request.Nonce, request.Digest, approve));
    }

    [Fact]
    public async Task FullFlowIssuesWorkingToken()
    {
        var (endpoints, tokens) = Build(approve: true);
        var clientId = await RegisterClientAsync(endpoints);

        var auth = await endpoints.AuthorizeAsync(AuthorizeQuery(clientId), Base, CancellationToken.None);
        Assert.Equal(302, auth.Status);
        Assert.Equal(State, Param(auth.Location!, "state"));

        var token = endpoints.Token(OAuthEndpoints.FormType, Form(
            ("grant_type", "authorization_code"),
            ("code", Param(auth.Location!, "code")),
            ("code_verifier", Verifier),
            ("client_id", clientId),
            ("redirect_uri", Redirect),
            ("resource", Resource)));
        Assert.Equal(200, token.Status);
        Assert.True(token.NoStore);

        var access = JsonDocument.Parse(token.Body!).RootElement.GetProperty("access_token").GetString()!;
        Assert.True(tokens.TryVerifyAccess(access, out var grant));
        Assert.Equal(clientId, grant!.ClientId);

        var gate = McpGate.Check(new GateRequest("http", "127.0.0.1:5058", "/mcp", null, "Bearer " + access), tokens);
        Assert.Null(gate.Status);
    }

    [Fact]
    public async Task DenyFlowRedirectsWithError()
    {
        var (endpoints, _) = Build(approve: false);
        var clientId = await RegisterClientAsync(endpoints);

        var auth = await endpoints.AuthorizeAsync(AuthorizeQuery(clientId), Base, CancellationToken.None);

        Assert.Equal(302, auth.Status);
        Assert.StartsWith(Redirect + "?", auth.Location);
        Assert.Equal("access_denied", Param(auth.Location!, "error"));
        Assert.Equal(State, Param(auth.Location!, "state"));
        Assert.Equal("", Param(auth.Location!, "code"));
    }

    [Fact]
    public async Task RegisterValidatesRedirects()
    {
        var (endpoints, _) = Build(approve: true);

        Assert.Equal(201, (await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody(Redirect))).Status);
        Assert.Equal(400, (await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody("https://evil.com/cb"))).Status);
        Assert.Equal(400, (await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody("http://127.0.0.1/cb?x=1"))).Status);
        var (rootEndpoints, _) = Build(approve: true, registryFile: "root-registry.json");
        Assert.Equal(201, (await rootEndpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody("http://localhost:3118/"))).Status);
        var (bareEndpoints, _) = Build(approve: true, registryFile: "bare-registry.json");
        Assert.Equal(201, (await bareEndpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody("http://localhost:3118"))).Status);
    }

    [Fact]
    public async Task ASecondRegistrationOfANameReplacesTheFirst()
    {
        var (endpoints, _) = Build(approve: true);

        var first = await RegisterClientAsync(endpoints);
        var again = await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody(Redirect));

        Assert.Equal(201, again.Status);
        var second = JsonDocument.Parse(again.Body!).RootElement.GetProperty("client_id").GetString();
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task TheClaudeAppCallbackIsAccepted()
    {
        var (endpoints, _) = Build(approve: true);

        var result = await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody("claude://claude.ai/mcp-auth-callback/sdk"));

        Assert.Equal(201, result.Status);
    }

    [Theory]
    [InlineData("claude://evil.example/mcp-auth-callback/sdk")]
    [InlineData("claude://claude.ai/other")]
    [InlineData("myapp://claude.ai/mcp-auth-callback/sdk")]
    public async Task OtherCustomSchemesAreRefused(string redirect)
    {
        var (endpoints, _) = Build(approve: true);

        Assert.Equal(400, (await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody(redirect))).Status);
    }

    [Fact]
    public async Task UnregisteredRedirectIsNotFollowed()
    {
        var (endpoints, _) = Build(approve: true);
        var clientId = await RegisterClientAsync(endpoints);
        var query = AuthorizeQuery(clientId);
        query["redirect_uri"] = "http://localhost:3119/other";

        var auth = await endpoints.AuthorizeAsync(query, Base, CancellationToken.None);

        Assert.Equal(400, auth.Status);
        Assert.Null(auth.Location);
    }

    [Fact]
    public void TokenErrorHasNoStoreToo()
    {
        var (endpoints, _) = Build(approve: true);

        var bad = endpoints.Token(OAuthEndpoints.FormType, Form(("grant_type", "authorization_code"), ("code", "nope")));

        Assert.Equal(400, bad.Status);
        Assert.True(bad.NoStore);
    }

    [Fact]
    public async Task BodySizeAndContentTypeChecked()
    {
        var (endpoints, _) = Build(approve: true);
        var big = new string('a', OAuthEndpoints.MaxBodyBytes + 1);

        Assert.Equal(415, endpoints.Token("text/plain", "grant_type=x").Status);
        Assert.Equal(413, endpoints.Token(OAuthEndpoints.FormType, big).Status);
        Assert.Equal(415, (await endpoints.RegisterAsync(OAuthEndpoints.FormType, RegisterBody(Redirect))).Status);
        Assert.Equal(413, (await endpoints.RegisterAsync(OAuthEndpoints.JsonType, big)).Status);

        var oversized = await OAuthEndpoints.ReadLimitedAsync(new MemoryStream(new byte[OAuthEndpoints.MaxBodyBytes + 1]), OAuthEndpoints.MaxBodyBytes, CancellationToken.None);
        Assert.Null(oversized);
        var small = await OAuthEndpoints.ReadLimitedAsync(new MemoryStream(new byte[10]), OAuthEndpoints.MaxBodyBytes, CancellationToken.None);
        Assert.NotNull(small);
    }
}
