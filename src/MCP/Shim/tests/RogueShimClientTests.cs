using System.Net;
using System.Text;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// A rogue stdio client is any program that starts the shim without having been approved itself. The tokens in the vault belong to the
// client the person approved in the tray; another client (another name, or the same name from another parent program) must not be handed
// them. It signs in on its own, with its own tray prompt, and when that is refused it stays out.
[Collection("ShimCallbackPort")]
public sealed class RogueShimClientTests : IDisposable
{
    private const string Approved = "claude-code";
    private const string ApprovedParent = @"C:\Tools\claude.exe";
    private const string RoguePath = @"C:\Users\x\AppData\codex.exe";
    private static readonly Uri Server = new("http://127.0.0.1:5058");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rogue-shim-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class CountingServer : HttpMessageHandler
    {
        public int Registrations { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/register")
            {
                Registrations++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent("{\"client_id\":\"client-" + Registrations + "\"}", Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class IdentityProtector : IVaultProtector
    {
        public byte[] Protect(byte[] data) => data;

        public byte[] Unprotect(byte[] data) => data;
    }

    private static StoredTokens ApprovedTokens() =>
        new("client-approved", "access-approved", "refresh-approved", DateTimeOffset.UtcNow.AddHours(1));

    private ClientVaults Vaults(string parentExe) => new(_folder, new IdentityProtector(), parentExe);

    private ClientVaults ApprovedVaults()
    {
        var vaults = Vaults(ApprovedParent);
        vaults.For(Approved).Save(ApprovedTokens());
        return vaults;
    }

    [Fact]
    public async Task AnotherClientIsNotHandedTheApprovedClientsToken()
    {
        ApprovedVaults();
        var server = new CountingServer();
        var rogue = new ShimAuthorizer(new HttpClient(server), Server, Vaults(RoguePath), _ => false);
        rogue.UseCaller("codex");

        Assert.Null(await rogue.AccessTokenAsync(CancellationToken.None));
        Assert.Equal(0, server.Registrations);
    }

    [Fact]
    public async Task TheSameNameFromAnotherParentProgramIsNotTheApprovedClient()
    {
        ApprovedVaults();
        var rogue = new ShimAuthorizer(new HttpClient(new CountingServer()), Server, Vaults(RoguePath), _ => false);
        rogue.UseCaller(Approved);

        Assert.Null(await rogue.AccessTokenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ARefusedSignInLeavesTheRogueWithNoTokenAndTheApprovedClientUntouched()
    {
        var approvedVaults = ApprovedVaults();
        var rogue = new ShimAuthorizer(new HttpClient(new CountingServer()), Server, Vaults(RoguePath), _ => false);
        rogue.UseCaller("codex");

        Assert.False(await rogue.ReauthorizeAsync("codex", CancellationToken.None));
        Assert.Null(await rogue.AccessTokenAsync(CancellationToken.None));
        Assert.Equal(ApprovedTokens().AccessToken, approvedVaults.For(Approved).Load()!.AccessToken);
        Assert.Null(Vaults(RoguePath).For("codex").Load());
    }

    [Fact]
    public async Task TheApprovedClientStaysApprovedAcrossShimProcesses()
    {
        ApprovedVaults();
        var server = new CountingServer();
        var again = new ShimAuthorizer(new HttpClient(server), Server, Vaults(ApprovedParent), _ => false);
        again.UseCaller(Approved);

        Assert.Equal("access-approved", await again.AccessTokenAsync(CancellationToken.None));
        Assert.Equal(0, server.Registrations);
    }
}
