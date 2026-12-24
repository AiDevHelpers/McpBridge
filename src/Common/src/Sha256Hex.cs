using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.Common;

/// <summary>SHA-256 of text as upper-case hex, the form the pins and plan hashes are stored in.</summary>
public static class Sha256Hex
{
    public static string OfText(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
