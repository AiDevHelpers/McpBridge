using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// Wraps the vault key with a non-exportable RSA-2048 key held by the TPM (Microsoft Platform Crypto Provider). Anyone can encrypt with the
/// public half, but only the TPM can decrypt, and the key's machine ACL grants Administrators only, so the elevated broker unwraps and
/// nothing else on the machine does. The key is bound to this TPM: a copied vault folder cannot be opened elsewhere, and a TPM clear
/// makes the vault unrecoverable except from a recovery export. This is separate from the signing key in <see cref="TpmKeys"/>, which
/// cannot decrypt.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TpmKeyProtector(string keyName = TpmKeyProtector.DefaultKeyName) : IKeyProtector
{
    public const string DefaultKeyName = "AiDevHelpers.SecretVault.Wrap";

    private const string AdminsOnlySddl = "O:BAG:SYD:(A;;GA;;;BA)";
    private const int DaclSecurityInformation = 4;
    private const int KeyBits = 2048;
    private static readonly CngProvider Provider = CngProvider.MicrosoftPlatformCryptoProvider;

    public ProtectionMode Mode => ProtectionMode.Tpm;

    /// <summary>Creates the TPM key on first use (needs administrator rights).</summary>
    public byte[] Protect(byte[] data)
    {
        using var rsa = new RSACng(CngKey.Exists(keyName, Provider, CngKeyOpenOptions.MachineKey)
            ? CngKey.Open(keyName, Provider, CngKeyOpenOptions.MachineKey)
            : Create());
        return rsa.Encrypt(data, RSAEncryptionPadding.OaepSHA256);
    }

    /// <summary>Throws <see cref="CryptographicException"/> when the key is missing or the data was not wrapped by it.</summary>
    public byte[] Unprotect(byte[] data)
    {
        if (!CngKey.Exists(keyName, Provider, CngKeyOpenOptions.MachineKey))
            throw new CryptographicException("The TPM wrapping key does not exist on this machine.");

        using var rsa = new RSACng(CngKey.Open(keyName, Provider, CngKeyOpenOptions.MachineKey));
        return rsa.Decrypt(data, RSAEncryptionPadding.OaepSHA256);
    }

    public static void Delete(string name)
    {
        if (!CngKey.Exists(name, Provider, CngKeyOpenOptions.MachineKey))
            return;

        using var key = CngKey.Open(name, Provider, CngKeyOpenOptions.MachineKey);
        key.Delete();
    }

    private CngKey Create()
    {
        var descriptor = new RawSecurityDescriptor(AdminsOnlySddl);
        var acl = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(acl, 0);

        var parameters = new CngKeyCreationParameters
        {
            Provider = Provider,
            KeyUsage = CngKeyUsages.Decryption,
            KeyCreationOptions = CngKeyCreationOptions.MachineKey,
            ExportPolicy = CngExportPolicies.None,
        };
        parameters.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(KeyBits), CngPropertyOptions.None));
        parameters.Parameters.Add(new CngProperty("Security Descr", acl, (CngPropertyOptions)DaclSecurityInformation));
        return CngKey.Create(CngAlgorithm.Rsa, keyName, parameters);
    }
}
