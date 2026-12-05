namespace AiDevHelpers.Updates;

/// <summary>
/// Reads the development signing public key from machine-only config. Debug builds only: the Host passes the key
/// list to the verifier and allows dev packages only in debug builds. The file holds the raw 32-byte Ed25519 public key
/// as base64. A missing file means no dev key is installed.
/// </summary>
public static class DevSigningKey
{
    /// <summary>Loads the dev key, or returns null when the file does not exist.</summary>
    /// <exception cref="InvalidDataException">The file does not hold a base64 32-byte key.</exception>
    public static PackageSigningKey? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(File.ReadAllText(path).Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"Dev signing key '{path}' is not base64.", ex);
        }

        if (raw.Length != 32)
        {
            throw new InvalidDataException($"Dev signing key '{path}' is {raw.Length} bytes; an Ed25519 public key is 32.");
        }

        return new PackageSigningKey("dev", raw, Active: true);
    }
}
