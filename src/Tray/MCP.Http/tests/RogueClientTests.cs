using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

// A rogue process is any program on this machine that is not an approved client: it can call the loopback port, register itself, and
// guess or replay what it sees. These tests check that only an approved client gets a working token, with the tray's yes behind it.
public sealed class RogueClientTests : IDisposable
{
    private const string Base = "http://127.0.0.1:5058";
    private const string Resource = Base + "/mcp";
    private const string Redirect = "http://localhost:3118/callback";
    private const string State = "st";

    // RFC 7636 appendix B example pair.
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    private const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rogue-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime _now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public RogueClientTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class Answer(bool approve) : IClientConnectChannel
    {
        public Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct) =>
            Task.FromResult<ClientConnectReply?>(new ClientConnectReply(request.Nonce, request.Digest, approve));
    }

    private sealed class Server(OAuthEndpoints endpoints, ClientTokenStore tokens, ClientRegistry registry, ClientAdmin admin)
    {
        public OAuthEndpoints Endpoints { get; } = endpoints;
        public ClientTokenStore Tokens { get; } = tokens;
        public ClientRegistry Registry { get; } = registry;
        public ClientAdmin Admin { get; } = admin;
    }

    private Server Build(bool approve)
    {
        var registry = new ClientRegistry(Path.Combine(_folder, "registry.json"), new PassThroughProtector(), () => _now);
        var tokens = new ClientTokenStore(Path.Combine(_folder, "tokens.json"), new PassThroughProtector(), () => new DateTimeOffset(_now));
        var codes = new AuthCodeStore(() => new DateTimeOffset(_now));
        var approver = new ClientConnectApprover(new Answer(approve), () => _now);
        return new Server(new OAuthEndpoints(registry, codes, tokens, approver), tokens, registry, new ClientAdmin(registry, tokens));
    }

    private static string RegisterBody(string name) =>
        "{\"client_name\":\"" + name + "\",\"redirect_uris\":[\"" + Redirect + "\"]}";

    private static async Task<string> RegisterAsync(OAuthEndpoints endpoints, string name)
    {
        var result = await endpoints.RegisterAsync(OAuthEndpoints.JsonType, RegisterBody(name));
        Assert.Equal(201, result.Status);
        return JsonDocument.Parse(result.Body!).RootElement.GetProperty("client_id").GetString()!;
    }

    private static Dictionary<string, string> Query(string clientId) => new()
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

    private static string CodeFrom(string location)
    {
        foreach (var pair in new Uri(location).Query.TrimStart('?').Split('&'))
        {
            var parts = pair.Split('=', 2);
            if (parts[0] == "code")
            {
                return Uri.UnescapeDataString(parts[1]);
            }
        }

        return "";
    }

    private static GateDecision Gate(ClientTokenStore tokens, string header) =>
        McpGate.Check(new GateRequest("http", "127.0.0.1:5058", "/mcp", null, header), tokens);

    [Fact]
    public async Task AnUnapprovedClientGetsNoToken()
    {
        var server = Build(approve: false);
        var rogue = await RegisterAsync(server.Endpoints, "Rogue");

        var auth = await server.Endpoints.AuthorizeAsync(Query(rogue), Base, CancellationToken.None);
        Assert.Contains("error=access_denied", auth.Location);
        Assert.DoesNotContain("code=", auth.Location);

        // It cannot redeem a code it made up, and the gate refuses any token it invents.
        var guessed = server.Endpoints.Token(OAuthEndpoints.FormType, Form(
            ("grant_type", "authorization_code"), ("code", "guessed"), ("code_verifier", Verifier),
            ("client_id", rogue), ("redirect_uri", Redirect), ("resource", Resource)));
        Assert.Equal(400, guessed.Status);
        Assert.Equal(401, Gate(server.Tokens, "Bearer " + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))).Status);
    }

    [Fact]
    public void AForgedBearerTokenIsRefused()
    {
        var server = Build(approve: true);

        Assert.Equal(401, Gate(server.Tokens, "Bearer forged-token").Status);
        Assert.Equal(401, Gate(server.Tokens, "Bearer ").Status);
        Assert.Equal(401, Gate(server.Tokens, null!).Status);
    }

    [Fact]
    public async Task ACodeIssuedToOneClientCannotBeUsedByAnother()
    {
        var server = Build(approve: true);
        var approved = await RegisterAsync(server.Endpoints, "Approved");
        var other = await RegisterAsync(server.Endpoints, "Other");

        var auth = await server.Endpoints.AuthorizeAsync(Query(approved), Base, CancellationToken.None);
        var stolen = CodeFrom(auth.Location!);

        // The other process presents the stolen code with its own client id: refused.
        var replay = server.Endpoints.Token(OAuthEndpoints.FormType, Form(
            ("grant_type", "authorization_code"), ("code", stolen), ("code_verifier", Verifier),
            ("client_id", other), ("redirect_uri", Redirect), ("resource", Resource)));
        Assert.Equal(400, replay.Status);
    }

    [Fact]
    public async Task AStolenCodeIsUselessWithoutTheVerifier()
    {
        var server = Build(approve: true);
        var approved = await RegisterAsync(server.Endpoints, "Approved");
        var auth = await server.Endpoints.AuthorizeAsync(Query(approved), Base, CancellationToken.None);

        var wrong = server.Endpoints.Token(OAuthEndpoints.FormType, Form(
            ("grant_type", "authorization_code"), ("code", CodeFrom(auth.Location!)), ("code_verifier", new string('x', 43)),
            ("client_id", approved), ("redirect_uri", Redirect), ("resource", Resource)));

        Assert.Equal(400, wrong.Status);
    }

    [Fact]
    public async Task ACodeCannotBeSpentForAnotherResource()
    {
        var server = Build(approve: true);
        var approved = await RegisterAsync(server.Endpoints, "Approved");
        var auth = await server.Endpoints.AuthorizeAsync(Query(approved), Base, CancellationToken.None);

        var elsewhere = server.Endpoints.Token(OAuthEndpoints.FormType, Form(
            ("grant_type", "authorization_code"), ("code", CodeFrom(auth.Location!)), ("code_verifier", Verifier),
            ("client_id", approved), ("redirect_uri", Redirect), ("resource", Base + "/other")));

        Assert.Equal(400, elsewhere.Status);
    }

    [Fact]
    public async Task ARevokedClientIsRefusedAgain()
    {
        var server = Build(approve: true);
        var approved = await RegisterAsync(server.Endpoints, "Approved");
        var auth = await server.Endpoints.AuthorizeAsync(Query(approved), Base, CancellationToken.None);
        var token = server.Endpoints.Token(OAuthEndpoints.FormType, Form(
            ("grant_type", "authorization_code"), ("code", CodeFrom(auth.Location!)), ("code_verifier", Verifier),
            ("client_id", approved), ("redirect_uri", Redirect), ("resource", Resource)));
        var access = JsonDocument.Parse(token.Body!).RootElement.GetProperty("access_token").GetString()!;
        Assert.Null(Gate(server.Tokens, "Bearer " + access).Status);

        server.Admin.Revoke(approved);

        Assert.Equal(401, Gate(server.Tokens, "Bearer " + access).Status);
        var refresh = server.Endpoints.Token(OAuthEndpoints.FormType, Form(("grant_type", "refresh_token"), ("refresh_token", "anything")));
        Assert.Equal(400, refresh.Status);
    }
}
