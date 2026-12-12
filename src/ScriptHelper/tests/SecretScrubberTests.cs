using System.Text;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretScrubberTests
{
    private const string Secret = "p@ss w/rd=Zq81&x";

    private static SecretScrubber Scrubber(params string[] secrets) => new(secrets);

    [Fact]
    public void TheRawValueIsRemoved()
    {
        var text = Scrubber(Secret).Scrub($"before {Secret} after");

        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.Contains("before", text);
        Assert.Contains("after", text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("xy")]
    public void Base64AtEveryAlignmentIsRemoved(string prefix)
    {
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(prefix + Secret + "tail"));
        var text = Scrubber(Secret).Scrub("token=" + encoded + " end");

        var decodedStable = Convert.ToBase64String(Encoding.UTF8.GetBytes(Secret));
        Assert.DoesNotContain(decodedStable[4..^4], text, StringComparison.Ordinal);
        Assert.DoesNotContain(encoded, text, StringComparison.Ordinal);
    }

    [Fact]
    public void UrlEncodedHexAndJsonFormsAreRemoved()
    {
        var scrubber = Scrubber(Secret);
        var forms = new[]
        {
            Uri.EscapeDataString(Secret),
            Uri.EscapeDataString(Secret).ToLowerInvariant(),
            Convert.ToHexString(Encoding.UTF8.GetBytes(Secret)),
            Convert.ToHexString(Encoding.UTF8.GetBytes(Secret)).ToLowerInvariant(),
            System.Text.Json.JsonEncodedText.Encode(Secret).ToString(),
        };

        foreach (var form in forms)
            Assert.DoesNotContain(form, scrubber.Scrub("a " + form + " b"), StringComparison.Ordinal);
    }

    [Fact]
    public void ACutOffStartOfTheValueAtTheEndOfTheTextIsRemoved()
    {
        var text = Scrubber(Secret).Scrub("output ends " + Secret[..9]);

        Assert.DoesNotContain(Secret[..9], text, StringComparison.Ordinal);
    }

    [Fact]
    public void TextWithoutTheSecretIsUntouched()
    {
        const string plain = "nothing to see here, 12345 and abc";

        Assert.Equal(plain, Scrubber(Secret).Scrub(plain));
    }

    [Fact]
    public void EverySecretInTheSetIsRemoved()
    {
        var text = Scrubber("first-secret-1", "second-secret-2").Scrub("a first-secret-1 b second-secret-2 c");

        Assert.DoesNotContain("first-secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("second-secret", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptySecretIsIgnoredNotReplacedEverywhere()
    {
        Assert.Equal("abc", Scrubber(string.Empty).Scrub("abc"));
    }

    [Fact]
    public void TheMarkerNeverContainsTheValue()
    {
        Assert.DoesNotContain("Zq81", Scrubber(Secret).Scrub(Secret), StringComparison.Ordinal);
    }
}
