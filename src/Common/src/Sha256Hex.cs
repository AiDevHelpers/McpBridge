using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.Common;

/// <summary>SHA-256 as upper-case hex, the form the pins and plan hashes are stored in. Callers that need lower case convert the result.</summary>
public static class Sha256Hex
{
    public static string OfText(string text) => OfBytes(Encoding.UTF8.GetBytes(text));

    public static string OfBytes(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    public static string OfStream(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));

    public static string OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return OfStream(stream);
    }
}
