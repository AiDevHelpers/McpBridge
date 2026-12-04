using System.Net;
using System.Text;
using System.Web;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// Several stdio shims can run at once for one approved client. They share one token file, so none may register again (each registration
// would show as another entry), and the refresh token is single-use: a shim must use the token another shim rotated to, because presenting
// a spent one makes the server revoke the grant for all of them.
[Collection("ShimCallbackPort")]
public sealed class MultiShimTests : IDisposable
{
    private static readonly Uri Server = new("http://127.0.0.1:5058");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "multi-shim-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>Answers like the server: one registration per call, and a refresh token that works once.</summary>
    private sealed class RotatingServer : HttpMessageHandler
    {
        private int _issued;

        public int Registrations { get; private set; }

        public bool Revoked { get; private set; }

        public string CurrentRefresh { get; private set; } = "refresh-1";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/register")
            {
                Registrations++;
                return Respond(HttpStatusCode.Created, "{\"client_id\":\"client-1\"}");
            }

            if (path == "/token")
            {
                // A short pause, so two refreshes sent at once are both in flight before either is answered.
                await Task.Delay(50, ct);
                var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
                if (Revoked || form["refresh_token"] != CurrentRefresh)
                {
                    // A spent or unknown refresh token revokes the grant for every shim that shares it.
                    Revoked = true;
                    return Respond(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}");
                }

                _issued++;
                CurrentRefresh = "refresh-" + (_issued + 1);
                return Respond(HttpStatusCode.OK,
                    "{\"access_token\":\"access-" + _issued + "\",\"refresh_token\":\"" + CurrentRefresh + "\",\"expires_in\":3600}");
            }

            return Respond(HttpStatusCode.NotFound, "{}");
        }

        private static HttpResponseMessage Respond(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class IdentityProtector : IVaultProtector
    {
        public byte[] Protect(byte[] data) => data;

        public byte[] Unprotect(byte[] data) => data;
    }

    [Fact]
    public async Task TwoShimsSharingOneApprovedClientRegisterNothingAndStayApproved()
    {
        var path = Path.Combine(_folder, "tokens.json");
        new TokenVault(path, new IdentityProtector()).Save(
            new StoredTokens("client-1", "access-0", "refresh-1", DateTimeOffset.UtcNow.AddHours(-1)));
        var server = new RotatingServer();
        var http = new HttpClient(server);

        // Both shims start from the same file before either refreshes, as two stdio processes would.
        var first = new ShimAuthorizer(http, Server, new TokenVault(path, new IdentityProtector()), _ => true);
        var second = new ShimAuthorizer(http, Server, new TokenVault(path, new IdentityProtector()), _ => true);

        var firstToken = await first.AccessTokenAsync(CancellationToken.None);
        var secondToken = await second.AccessTokenAsync(CancellationToken.None);

        Assert.NotNull(firstToken);
        Assert.NotNull(secondToken);
        Assert.False(server.Revoked);
        Assert.Equal(0, server.Registrations);
    }

    /// <summary>Registers, and signs in by code: the browser is simulated by sending the callback the server would redirect to.</summary>
    private sealed class FirstSignInServer : HttpMessageHandler
    {
        private int _issued;

        public int Registrations { get; private set; }

        public string CurrentRefresh { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/register")
            {
                Registrations++;
                return Json(HttpStatusCode.Created, "{\"client_id\":\"client-1\"}");
            }

            if (path == "/token")
            {
                await Task.Delay(50, ct);
                var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
                if (form["grant_type"] == "authorization_code" && form["code"] == "code-1")
                {
                    return Issue();
                }

                if (form["grant_type"] == "refresh_token" && form["refresh_token"] == CurrentRefresh)
                {
                    return Issue();
                }

                return Json(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}");
            }

            return Json(HttpStatusCode.NotFound, "{}");
        }

        private HttpResponseMessage Issue()
        {
            _issued++;
            CurrentRefresh = "refresh-" + _issued;
            return Json(HttpStatusCode.OK,
                "{\"access_token\":\"access-" + _issued + "\",\"refresh_token\":\"" + CurrentRefresh + "\",\"expires_in\":3600}");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    /// <summary>Plays the browser: reads the authorize request and sends the code back to the shim's loopback listener.</summary>
    private static bool SimulatedBrowser(Uri authorize)
    {
        var state = HttpUtility.ParseQueryString(authorize.Query)["state"];
        _ = Task.Run(async () =>
        {
            using var client = new HttpClient();
            await client.GetAsync("http://127.0.0.1:48717/callback?code=code-1&state=" + Uri.EscapeDataString(state!));
        });
        return true;
    }

    [Fact]
    public async Task AfterARefusedRefreshTheNextSignInRegistersAgain()
    {
        var path = Path.Combine(_folder, "tokens.json");
        new TokenVault(path, new IdentityProtector()).Save(
            new StoredTokens("client-old", "access-old", "refresh-old", DateTimeOffset.UtcNow.AddHours(-1)));
        var server = new FirstSignInServer();
        var shim = new ShimAuthorizer(new HttpClient(server), Server, new TokenVault(path, new IdentityProtector()), SimulatedBrowser);

        // The server refuses the stored refresh (its registration was revoked and deleted), so the shim clears it and registers again.
        Assert.True(await shim.ReauthorizeAsync("Claude Code", CancellationToken.None));
        Assert.Equal(1, server.Registrations);
    }

    [Fact]
    public async Task ACleanedRecordWithAStaleClientIdRegistersInsteadOfReusingIt()
    {
        var path = Path.Combine(_folder, "tokens.json");
        new TokenVault(path, new IdentityProtector()).Save(
            new StoredTokens("client-old", "", "", DateTimeOffset.MinValue));
        var server = new FirstSignInServer();
        var shim = new ShimAuthorizer(new HttpClient(server), Server, new TokenVault(path, new IdentityProtector()), SimulatedBrowser);

        Assert.True(await shim.ReauthorizeAsync("Claude Code", CancellationToken.None));
        Assert.Equal(1, server.Registrations);
    }

    [Fact]
    public async Task TwoShimsWithNoApprovedClientRegisterOnce()
    {
        var path = Path.Combine(_folder, "tokens.json");
        var server = new FirstSignInServer();
        var http = new HttpClient(server);
        var first = new ShimAuthorizer(http, Server, new TokenVault(path, new IdentityProtector()), SimulatedBrowser);
        var second = new ShimAuthorizer(http, Server, new TokenVault(path, new IdentityProtector()), SimulatedBrowser);

        // Both are asked for a token at once, with no approved client yet, as two stdio shims starting together would be.
        var results = await Task.WhenAll(
            first.ReauthorizeAsync("Claude Code", CancellationToken.None),
            second.ReauthorizeAsync("Claude Code", CancellationToken.None));

        Assert.All(results, Assert.True);
        Assert.Equal(1, server.Registrations);
    }

    [Fact]
    public async Task TwoShimsRefreshingAtOnceDoNotRevokeEachOther()
    {
        var path = Path.Combine(_folder, "tokens.json");
        new TokenVault(path, new IdentityProtector()).Save(
            new StoredTokens("client-1", "access-0", "refresh-1", DateTimeOffset.UtcNow.AddHours(-1)));
        var server = new RotatingServer();
        var http = new HttpClient(server);
        var first = new ShimAuthorizer(http, Server, new TokenVault(path, new IdentityProtector()), _ => true);
        var second = new ShimAuthorizer(http, Server, new TokenVault(path, new IdentityProtector()), _ => true);

        // Both start a refresh with the same refresh token at the same moment, as two stdio processes can.
        var tokens = await Task.WhenAll(
            first.AccessTokenAsync(CancellationToken.None),
            second.AccessTokenAsync(CancellationToken.None));

        Assert.All(tokens, token => Assert.NotNull(token));
        Assert.False(server.Revoked);
    }
}
