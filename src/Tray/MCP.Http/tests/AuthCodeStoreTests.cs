using System.Text;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

public sealed class AuthCodeStoreTests
{
    // RFC 7636 appendix B example pair.
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    private const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
    private const string Client = "claude-code";
    private const string Redirect = "http://localhost:3118/callback";
    private const string Resource = "http://127.0.0.1:5058/mcp";

    private DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private AuthCodeStore Store() => new(() => _now);

    private string? IssueValid(AuthCodeStore store) =>
        store.Issue(Client, Redirect, Challenge, "S256", Resource);

    [Fact]
    public void RightVerifierRedeems()
    {
        var store = Store();
        var code = IssueValid(store);

        var grant = store.Redeem(code!, Verifier, Client, Redirect, Resource);

        Assert.NotNull(grant);
        Assert.Equal(Client, grant!.ClientId);
        Assert.Equal(Redirect, grant.RedirectUri);
        Assert.Equal(Resource, grant.Resource);
    }

    [Fact]
    public void WrongVerifierRejected()
    {
        var store = Store();
        var code = IssueValid(store);
        var wrong = new string('x', 43);

        Assert.Null(store.Redeem(code!, wrong, Client, Redirect, Resource));
    }

    [Fact]
    public void CodeUsableOnce()
    {
        var store = Store();
        var code = IssueValid(store);

        Assert.NotNull(store.Redeem(code!, Verifier, Client, Redirect, Resource));
        Assert.Null(store.Redeem(code!, Verifier, Client, Redirect, Resource));
    }

    [Fact]
    public void CodeSpentEvenOnWrongVerifier()
    {
        var store = Store();
        var code = IssueValid(store);

        store.Redeem(code!, new string('x', 43), Client, Redirect, Resource);

        Assert.Null(store.Redeem(code!, Verifier, Client, Redirect, Resource));
    }

    [Fact]
    public void CodeExpiresAfter60s()
    {
        var store = Store();
        var early = IssueValid(store);
        var late = IssueValid(store);

        _now = _now.AddSeconds(59);
        Assert.NotNull(store.Redeem(early!, Verifier, Client, Redirect, Resource));

        _now = _now.AddSeconds(1); // exactly 60 s after issue
        Assert.Null(store.Redeem(late!, Verifier, Client, Redirect, Resource));
    }

    [Fact]
    public void PlainMethodRejected()
    {
        var store = Store();

        Assert.Null(store.Issue(Client, Redirect, Verifier, "plain", Resource));
        Assert.Null(store.Issue(Client, Redirect, Challenge, "", Resource));
    }

    [Fact]
    public void ResourceMismatchRejected()
    {
        var store = Store();
        var code = IssueValid(store);

        Assert.Null(store.Redeem(code!, Verifier, Client, Redirect, "http://127.0.0.1:5058/other"));
    }

    [Fact]
    public void ClientOrRedirectMismatchRejected()
    {
        var store = Store();
        var code = IssueValid(store);

        Assert.Null(store.Redeem(code!, Verifier, "other-client", Redirect, Resource));
        Assert.Null(store.Redeem(code!, Verifier, Client, "http://localhost:3119/callback", Resource));
    }
}
