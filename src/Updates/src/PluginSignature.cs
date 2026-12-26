using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace AiDevHelpers.Updates;

/// <summary>
/// A publisher's detached Ed25519 signature, plugin.xml.sig, over plugin.xml. The manifest lists the hash of every assembly, so the
/// signature covers them.
/// </summary>
public static class PluginSignature
{
    private const int KeyLength = 32;
    private const int SignatureLength = 64;

    /// <summary>True when the text is a base64 Ed25519 public key.</summary>
    public static bool IsPublicKey(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.TryFromBase64String(text, new byte[text.Length], out var length) && length == KeyLength;
    }

    /// <summary>True when the key signed the plugin.xml that has this SHA-256. Anything missing or unreadable is false.</summary>
    public static bool IsSignedBy(string pluginFolder, string manifestSha256, string publicKey)
    {
        if (!IsPublicKey(publicKey))
        {
            return false;
        }

        try
        {
            var manifest = File.ReadAllBytes(Path.Combine(pluginFolder, "plugin.xml"));
            var signature = File.ReadAllBytes(Path.Combine(pluginFolder, "plugin.xml.sig"));
            if (signature.Length != SignatureLength
                || !string.Equals(Convert.ToHexString(SHA256.HashData(manifest)), manifestSha256, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var verifier = new Ed25519Signer();
            verifier.Init(false, new Ed25519PublicKeyParameters(Convert.FromBase64String(publicKey), 0));
            verifier.BlockUpdate(manifest, 0, manifest.Length);
            return verifier.VerifySignature(signature);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
