using System.Net;
using System.Text;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// A refused refresh (the grant was revoked, which deleted the registration) must clear the client id and the tokens, so the next call registers and signs in again.
public sealed class ShimRecoveryTests : IDisposable
{
    private static readonly Uri Server = new("http://127.0.0.1:5058");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "shim-recovery-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class RevokedGrantServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("{\"error\":\"invalid_grant\"}", Encoding.UTF8, "application/json"),
            });
    }

    private sealed class IdentityProtector : IVaultProtector
    {
        public byte[] Protect(byte[] data) => data;

        public byte[] Unprotect(byte[] data) => data;
    }

    [Fact]
    public async Task ARefusedRefreshClearsTheClientAndTheTokens()
    {
        var path = Path.Combine(_folder, "tokens.json");
        var vault = new TokenVault(path, new IdentityProtector());
        vault.Save(new StoredTokens("client-1", "access-old", "refresh-old", DateTimeOffset.UtcNow.AddHours(-1)));
        var authorizer = new ShimAuthorizer(new HttpClient(new RevokedGrantServer()), Server, vault, _ => false);

        Assert.Null(await authorizer.AccessTokenAsync(CancellationToken.None));

        var kept = vault.Load();
        Assert.NotNull(kept);
        Assert.Equal("", kept!.ClientId);
        Assert.Equal("", kept.RefreshToken);
        Assert.Equal("", kept.AccessToken);
    }

    [Fact]
    public async Task AClearedRecordWithAnExpiryOfMinValueDoesNotThrow()
    {
        var path = Path.Combine(_folder, "tokens.json");
        var vault = new TokenVault(path, new IdentityProtector());
        vault.Save(new StoredTokens("client-1", "", "", DateTimeOffset.MinValue));
        var authorizer = new ShimAuthorizer(new HttpClient(new RevokedGrantServer()), Server, vault, _ => false);

        Assert.Null(await authorizer.AccessTokenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AServerErrorOtherThanRefusalKeepsTheVault()
    {
        var path = Path.Combine(_folder, "tokens.json");
        var vault = new TokenVault(path, new IdentityProtector());
        vault.Save(new StoredTokens("client-1", "access-old", "refresh-old", DateTimeOffset.UtcNow.AddHours(-1)));
        var server = new HttpClient(new FailingServer());
        var authorizer = new ShimAuthorizer(server, Server, vault, _ => false);

        Assert.Null(await authorizer.AccessTokenAsync(CancellationToken.None));

        Assert.True(File.Exists(path));
    }

    private sealed class FailingServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
    }
}
