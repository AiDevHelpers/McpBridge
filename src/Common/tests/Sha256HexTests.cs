using Xunit;

namespace AiDevHelpers.Common.Tests;

public sealed class Sha256HexTests
{
    [Fact]
    public void OfText_IsUpperCaseHexOfUtf8Sha256()
    {
        // SHA-256 of "abc" in upper-case hex.
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", Sha256Hex.OfText("abc"));
    }

    [Fact]
    public void OfText_HashesUtf8Bytes()
    {
        Assert.Equal(Sha256Hex.OfText("é"), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("é"u8.ToArray())));
    }
}
