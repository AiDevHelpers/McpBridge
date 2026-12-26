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

    private const string Abc = "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";

    [Fact]
    public void OfBytes_IsUpperCaseHex() => Assert.Equal(Abc, Sha256Hex.OfBytes("abc"u8.ToArray()));

    [Fact]
    public void OfStream_HashesFromTheCurrentPosition()
    {
        using var stream = new MemoryStream("xabc"u8.ToArray()) { Position = 1 };
        Assert.Equal(Abc, Sha256Hex.OfStream(stream));
    }

    [Fact]
    public void OfFile_HashesTheFileBytes()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, "abc"u8.ToArray());
            Assert.Equal(Abc, Sha256Hex.OfFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OfText_HashesUtf8Bytes()
    {
        Assert.Equal(Sha256Hex.OfText("é"), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("é"u8.ToArray())));
    }
}
