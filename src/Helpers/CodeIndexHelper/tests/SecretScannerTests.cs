using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class SecretScannerTests
{
    private readonly SecretScanner _scanner = new();

    [Fact]
    public void MicrosoftSeedsAreFound()
    {
        Assert.NotEmpty(Seeds.Microsoft);
        foreach (var seed in Seeds.Microsoft)
            Assert.True(_scanner.Scan(seed).Count > 0, "not found: " + seed.Length + " chars");
    }

    [Theory]
    [InlineData(Seeds.Password, "password")]
    [InlineData(Seeds.ApiKey, "ApiKey")]
    [InlineData(Seeds.ApiKey, "client_secret")]
    public void ValueUnderASecretLikeNameIsFound(string value, string name) =>
        Assert.NotEmpty(_scanner.Scan(value, name));

    [Fact]
    public void PemKeyConnectionStringAndEntropyTokenAreFound()
    {
        Assert.NotEmpty(_scanner.Scan("-----BEGIN RSA PRIVATE KEY-----" + Seeds.PemBody));
        Assert.NotEmpty(_scanner.Scan("Server=db;User=app;Password=" + Seeds.ConnectionPassword + ";"));
        Assert.NotEmpty(_scanner.Scan(Seeds.EntropyToken));
        Assert.NotEmpty(_scanner.Scan("https://user:" + Seeds.Password + "@host.example/path"));
    }

    [Theory]
    [InlineData("Ring authentication failed for this camera.", null)]
    [InlineData("https://example.com/api/v1/ring", null)]
    [InlineData("Microsoft.Extensions.Logging.ILogger", null)]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301", null)]
    [InlineData("Password is required", "RequiredMessage")]
    [InlineData("strict", "Mode")]
    public void OrdinaryTextIsNotFlagged(string text, string? name) =>
        Assert.Empty(_scanner.Scan(text, name));

    [Fact]
    public void FindingsCarryRuleAndPositionButNeverTheValue()
    {
        var text = "x " + Seeds.EntropyToken + " y";

        var finding = Assert.Single(_scanner.Scan(text));

        Assert.False(string.IsNullOrEmpty(finding.RuleId));
        Assert.Equal(2, finding.Start);
        Assert.Equal(Seeds.EntropyToken.Length, finding.Length);
        Assert.DoesNotContain(Seeds.EntropyToken, finding.ToString());
    }

    [Fact]
    public void RedactReplacesEveryFoundSpan()
    {
        var redacted = _scanner.Redact("a " + Seeds.EntropyToken + " b " + Seeds.Microsoft[0]);

        Assert.DoesNotContain(Seeds.EntropyToken, redacted);
        Assert.DoesNotContain(Seeds.Microsoft[0], redacted);
        Assert.StartsWith("a ", redacted);
    }
}
