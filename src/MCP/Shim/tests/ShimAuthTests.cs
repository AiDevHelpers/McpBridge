using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// The shim signs in like any client: PKCE, then the approval in the tray, then a token it keeps (protected) for later calls.
public sealed class ShimAuthTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "shim-auth-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void PkceChallengeMatchesTheRfcExample()
    {
        // RFC 7636 appendix B.
        Assert.Equal(
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            Pkce.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Theory]
    [InlineData("claude-code", "Claude Code")]
    [InlineData("Cursor", "Cursor")]
    [InlineData("", "AI client")]
    [InlineData(null, "AI client")]
    public void TheApprovalNamesTheCallingClient(string? name, string expected)
    {
        Assert.Equal(expected, ShimAuthorizer.DisplayName(name));
    }

    [Fact]
    public void GeneratedVerifiersAreLongEnoughAndDiffer()
    {
        var first = Pkce.NewVerifier();
        var second = Pkce.NewVerifier();

        Assert.True(first.Length >= 43);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void TheVaultRoundTripsTokens()
    {
        var path = Path.Combine(_folder, "tokens.json");
        var tokens = new StoredTokens("client-1", "access-1", "refresh-1", new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

        new TokenVault(path, new IdentityProtector()).Save(tokens);
        var loaded = new TokenVault(path, new IdentityProtector()).Load();

        Assert.Equal(tokens, loaded);
    }

    [Fact]
    public void AMissingOrBrokenVaultLoadsAsEmpty()
    {
        var path = Path.Combine(_folder, "tokens.json");
        Assert.Null(new TokenVault(path, new IdentityProtector()).Load());

        Directory.CreateDirectory(_folder);
        File.WriteAllText(path, "not a token file");
        Assert.Null(new TokenVault(path, new IdentityProtector()).Load());
    }

    private sealed class IdentityProtector : IVaultProtector
    {
        public byte[] Protect(byte[] data) => data;

        public byte[] Unprotect(byte[] data) => data;
    }
}
