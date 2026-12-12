using System.Net;
using System.Text;
using System.Web;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// When the approved client's program moves (for example Claude Code's update puts it in a new version folder), the same client must be
// approved again in the tray, and that approval moves the saved vault to the new path instead of registering a second client.
[Collection("ShimCallbackPort")]
public sealed class PathChangeTests : IDisposable
{
    private const string OldParent = @"C:\Tools\2.1.334\claude.exe";
    private const string NewParent = @"C:\Tools\2.1.332\claude.exe";
    private static readonly Uri Server = new("http://127.0.0.1:5058");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "path-change-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class IdentityProtector : IVaultProtector
    {
        public byte[] Protect(byte[] data) => data;

        public byte[] Unprotect(byte[] data) => data;
    }

    /// <summary>Accepts the approved sign-in code and counts registrations.</summary>
    private sealed class SignInServer : HttpMessageHandler
    {
        public int Registrations { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/register")
            {
                Registrations++;
                return Task.FromResult(Respond(HttpStatusCode.Created, "{\"client_id\":\"client-new\"}"));
            }

            if (path == "/token")
            {
                var form = HttpUtility.ParseQueryString(request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult());
                return Task.FromResult(form["code"] == "code-1"
                    ? Respond(HttpStatusCode.OK, "{\"access_token\":\"access-new\",\"refresh_token\":\"refresh-new\",\"expires_in\":3600}")
                    : Respond(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}"));
            }

            return Task.FromResult(Respond(HttpStatusCode.NotFound, "{}"));
        }

        private static HttpResponseMessage Respond(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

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

    private ClientVaults Vaults(string parentExe) => new(_folder, new IdentityProtector(), parentExe);

    private void ApproveOldPath()
    {
        var vaults = Vaults(OldParent);
        vaults.For("Claude Code").Save(new StoredTokens("client-old", "access-old", "refresh-old", DateTimeOffset.UtcNow.AddHours(-1)));
        vaults.Remember("Claude Code");
    }

    [Fact]
    public async Task AMovedClientIsApprovedAgainAndItsVaultMovesToTheNewPath()
    {
        ApproveOldPath();
        var oldVaultFile = Vaults(OldParent).For("Claude Code").FilePath;
        var server = new SignInServer();
        var shim = new ShimAuthorizer(new HttpClient(server), Server, Vaults(NewParent), SimulatedBrowser);
        shim.UseCaller("Claude Code");

        Assert.True(await shim.ReauthorizeAsync("Claude Code", CancellationToken.None));
        Assert.Equal(0, server.Registrations);
        Assert.Equal("access-new", Vaults(NewParent).For("Claude Code").Load()!.AccessToken);
        Assert.False(File.Exists(oldVaultFile));
    }

    [Fact]
    public async Task ARefusedMovedClientKeepsTheOldVault()
    {
        ApproveOldPath();
        var oldVaultFile = Vaults(OldParent).For("Claude Code").FilePath;
        var shim = new ShimAuthorizer(new HttpClient(new SignInServer()), Server, Vaults(NewParent), _ => false);
        shim.UseCaller("Claude Code");

        Assert.False(await shim.ReauthorizeAsync("Claude Code", CancellationToken.None));
        Assert.True(File.Exists(oldVaultFile));
        Assert.Null(Vaults(NewParent).For("Claude Code").Load());
    }

    [Fact]
    public async Task AnotherNameIsNotMovedFromTheApprovedPath()
    {
        ApproveOldPath();
        var server = new SignInServer();
        var shim = new ShimAuthorizer(new HttpClient(server), Server, Vaults(NewParent), _ => false);
        shim.UseCaller("codex");

        Assert.False(await shim.ReauthorizeAsync("codex", CancellationToken.None));
        Assert.Null(Vaults(NewParent).For("codex").Load());
        Assert.Equal("client-old", Vaults(OldParent).For("Claude Code").Load()!.ClientId);
        Assert.True(File.Exists(Vaults(OldParent).For("Claude Code").FilePath));
    }
}
