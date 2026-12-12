using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

public sealed class ShimLogTests
{
    [Fact]
    public void AFingerprintIsEightHexDigitsAndNotTheToken()
    {
        const string token = "secret-access-token-value";

        var print = ShimLog.Fingerprint(token);

        Assert.Equal(8, print.Length);
        Assert.Matches("^[0-9A-F]{8}$", print);
        Assert.DoesNotContain(token, print);
    }

    [Fact]
    public void WritingBeforeInitializeDoesNotThrow()
    {
        ShimLog.Write("token loaded fingerprint=" + ShimLog.Fingerprint("abc"));
    }
}
