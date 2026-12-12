using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// Wraps the vault's data key. The vault only ever asks this seam to wrap or unwrap 32 bytes, so tests use a fake and
/// the TPM-backed protector (unit 10) slots in without touching the vault.
/// </summary>
public interface IKeyProtector
{
    /// <summary>How well this protector guards the key: <see cref="ProtectionMode.Tpm"/> or <see cref="ProtectionMode.AclOnly"/>.</summary>
    ProtectionMode Mode { get; }

    byte[] Protect(byte[] data);

    /// <summary>Throws <see cref="CryptographicException"/> when the data was not protected by this machine.</summary>
    byte[] Unprotect(byte[] data);
}

/// <summary>
/// Machine-scope DPAPI. Any process on the machine can unwrap the data, so what protects the vault is its Administrators-only
/// folder and the elevated broker, not this wrap; it only keeps the key out of a copied folder or disk image taken without the machine.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiKeyProtector : IKeyProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AiDevHelpers.SecretVault.v1");

    public ProtectionMode Mode => ProtectionMode.AclOnly;

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.LocalMachine);

    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine);
}
