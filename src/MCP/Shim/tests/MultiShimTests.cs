using System.Net;
using System.Text;
using System.Web;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// Several stdio shims can run at once for one approved client. They share one token file, so none may register again (each registration
// would show as another entry), and the refresh token is single-use: a shim must use the token another shim rotated to, because presenting
// a spent one makes the server revoke the grant for all of them.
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
