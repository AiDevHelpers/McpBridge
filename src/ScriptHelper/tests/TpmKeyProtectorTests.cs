using System.Security.Cryptography;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

/// <summary>
/// The vault key wrapped by a real TPM key. Run elevated on a machine with a TPM 2.0: <c>dotnet test --filter "Category=Tpm"</c>
/// (scripts/gate-tpm.ps1). Each test uses a throwaway key name and deletes it.
/// </summary>
[Trait("Category", "Tpm")]
public sealed class TpmKeyProtectorTests : IDisposable
{
    private readonly string _keyName = "AiDevHelpers.Test.Wrap." + Guid.NewGuid().ToString("N");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tpmvault-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
            TpmKeyProtector.Delete(_keyName);

        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [RequiresAdministratorFact]
    public void AKeyRoundTripsThroughTheTpmAndIsNotStoredInTheClear()
    {
        var protector = new TpmKeyProtector(_keyName);
        var key = RandomNumberGenerator.GetBytes(32);

        var wrapped = protector.Protect(key);

        Assert.Equal(ProtectionMode.Tpm, protector.Mode);
        Assert.NotEqual(key, wrapped);
        Assert.Equal(key, protector.Unprotect(wrapped));
    }

    [RequiresAdministratorFact]
    public void ADifferentTpmKeyCannotUnwrapIt()
    {
        var wrapped = new TpmKeyProtector(_keyName).Protect(RandomNumberGenerator.GetBytes(32));
        var other = new TpmKeyProtector(_keyName + ".other");
        try
        {
            other.Protect(RandomNumberGenerator.GetBytes(32));

            Assert.Throws<CryptographicException>(() => other.Unprotect(wrapped));
        }
        finally
        {
            TpmKeyProtector.Delete(_keyName + ".other");
        }
    }

    [RequiresAdministratorFact]
    public void AMissingTpmKeyIsACryptographicErrorNotACrash()
    {
        var wrapped = new TpmKeyProtector(_keyName).Protect(RandomNumberGenerator.GetBytes(32));
        TpmKeyProtector.Delete(_keyName);

        Assert.Throws<CryptographicException>(() => new TpmKeyProtector(_keyName).Unprotect(wrapped));
    }

    [RequiresAdministratorFact]
    public void AnAclOnlyVaultMovesToTheTpmAndKeepsItsSecret()
    {
        var old = new DpapiKeyProtector();
        SecretVault.Open(_dir, old, _ => true).Put("nuget-key", "tpm-canary-77");

        var vault = SecretVault.Open(_dir, new TpmKeyProtector(_keyName), _ => true, upgradeFrom: old);

        Assert.Equal(ProtectionMode.Tpm, vault.Mode);
        Assert.Equal("tpm-canary-77", vault.Get("nuget-key"));
        Assert.Throws<VaultException>(() => SecretVault.Open(_dir, old, _ => true));
    }
}
