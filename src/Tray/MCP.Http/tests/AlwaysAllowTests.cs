using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

// "Always allow" from the connection prompt applies to one registered client only: that client stops being asked, and revoking it clears it.
public sealed class AlwaysAllowTests : IDisposable
{
    private const string Base = "http://127.0.0.1:5058";
    private const string Redirect = "http://localhost:3118/callback";
    private const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "always-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime _now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public AlwaysAllowTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class Answer(bool approve, bool always) : IClientConnectChannel
    {
        public int Asked { get; private set; }

        public Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct)
        {
            Asked++;
            return Task.FromResult<ClientConnectReply?>(new ClientConnectReply(request.Nonce, request.Digest, approve, always));
        }
    }

    private (OAuthEndpoints Endpoints, ClientRegistry Registry, ClientAdmin Admin, Answer Channel) Build(bool approve, bool always)
    {
        var registry = new ClientRegistry(Path.Combine(_folder, "registry.json"), new PassThroughProtector(), () => _now);
        var tokens = new ClientTokenStore(Path.Combine(_folder, "tokens.json"), new PassThroughProtector(), () => new DateTimeOffset(_now));
        var channel = new Answer(approve, always);
        var endpoints = new OAuthEndpoints(registry, new AuthCodeStore(() => new DateTimeOffset(_now)), tokens,
            new ClientConnectApprover(channel, () => _now));
        return (endpoints, registry, new ClientAdmin(registry, tokens), channel);
    }

    private static Dictionary<string, string> Query(string clientId) => new()
    {
        ["response_type"] = "code",
        ["client_id"] = clientId,
        ["redirect_uri"] = Redirect,
        ["state"] = "s",
        ["code_challenge"] = Challenge,
        ["code_challenge_method"] = "S256",
        ["resource"] = Base + "/mcp",
    };

    private static async Task<string> RegisterAsync(OAuthEndpoints endpoints)
    {
        var result = await endpoints.RegisterAsync(OAuthEndpoints.JsonType,
            "{\"client_name\":\"Claude Code\",\"redirect_uris\":[\"" + Redirect + "\"]}");
        return System.Text.Json.JsonDocument.Parse(result.Body!).RootElement.GetProperty("client_id").GetString()!;
    }

    [Fact]
    public async Task AnAlwaysAllowedClientIsNotAskedAgain()
    {
        var (endpoints, registry, _, channel) = Build(approve: false, always: false);
        var clientId = await RegisterAsync(endpoints);
        registry.SetAlwaysAllowed(clientId, true);

        var auth = await endpoints.AuthorizeAsync(Query(clientId), Base, CancellationToken.None);

        Assert.Contains("code=", auth.Location);
        Assert.Equal(0, channel.Asked);
    }

    [Fact]
    public async Task AnAlwaysAnswerIsRememberedForThatClient()
    {
        var (endpoints, registry, _, _) = Build(approve: true, always: true);
        var clientId = await RegisterAsync(endpoints);

        await endpoints.AuthorizeAsync(Query(clientId), Base, CancellationToken.None);

        Assert.True(registry.Find(clientId)!.AlwaysAllowed);
    }

    [Fact]
    public async Task AnAllowOnceIsNotRemembered()
    {
        var (endpoints, registry, _, _) = Build(approve: true, always: false);
        var clientId = await RegisterAsync(endpoints);

        await endpoints.AuthorizeAsync(Query(clientId), Base, CancellationToken.None);

        Assert.False(registry.Find(clientId)!.AlwaysAllowed);
    }

    [Fact]
    public async Task AlwaysAllowSurvivesARestart()
    {
        var (endpoints, registry, _, _) = Build(approve: true, always: true);
        var clientId = await RegisterAsync(endpoints);
        await endpoints.AuthorizeAsync(Query(clientId), Base, CancellationToken.None);

        var reloaded = new ClientRegistry(Path.Combine(_folder, "registry.json"), new PassThroughProtector(), () => _now);

        Assert.True(reloaded.Find(clientId)!.AlwaysAllowed);
    }

    [Fact]
    public async Task RevokingClearsAlwaysAllow()
    {
        var (endpoints, registry, admin, _) = Build(approve: true, always: true);
        var clientId = await RegisterAsync(endpoints);
        await endpoints.AuthorizeAsync(Query(clientId), Base, CancellationToken.None);

        admin.Revoke(clientId);

        Assert.Null(registry.Find(clientId));
    }
}
