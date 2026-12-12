using System.Security.Cryptography;
using System.Text;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretVaultTests : IDisposable
{
    private const string Canary = "canary-Zq81vXp-4477";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vault-" + Guid.NewGuid().ToString("N"));

    public SecretVaultTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeProtector(ProtectionMode mode, byte key = 0x5A) : IKeyProtector
    {
        public ProtectionMode Mode => mode;

        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ key)).Prepend(key).ToArray();

        public byte[] Unprotect(byte[] data)
        {
            if (data.Length == 0 || data[0] != key)
                throw new CryptographicException("not protected by this machine");

            return data.Skip(1).Select(b => (byte)(b ^ key)).ToArray();
        }
    }

    private SecretVault Open(ProtectionMode mode = ProtectionMode.AclOnly, Func<string, bool>? acl = null, byte key = 0x5A) =>
        SecretVault.Open(_dir, new FakeProtector(mode, key), acl ?? (_ => true));

    [Fact]
    public void AValueRoundTripsAndNamesAreListed()
    {
        var vault = Open();
        vault.Put("nuget-key", Canary);
        vault.Put("deploy-token", "second-value-1");

        Assert.Equal(Canary, vault.Get("nuget-key"));
        Assert.Equal(["deploy-token", "nuget-key"], vault.Names());
        Assert.True(vault.Contains("nuget-key"));
    }

    [Fact]
    public void TheValueIsNotOnDiskInTheClear()
    {
        Open().Put("nuget-key", Canary);

        foreach (var file in Directory.EnumerateFiles(_dir))
        {
            var bytes = File.ReadAllBytes(file);
            Assert.DoesNotContain(Canary, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
            Assert.DoesNotContain(Canary, Convert.ToBase64String(bytes), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AValueSurvivesReopening()
    {
        Open().Put("nuget-key", Canary);

        Assert.Equal(Canary, Open().Get("nuget-key"));
    }

    [Fact]
    public void AFolderThatIsNotAdminOnlyIsRefused()
    {
        var error = Assert.Throws<VaultException>(() => Open(acl: _ => false));

        Assert.Contains("administrator", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AMachineThatOnceHadATpmNeverDowngradesToAclOnly()
    {
        Open(ProtectionMode.Tpm).Put("nuget-key", Canary);

        var error = Assert.Throws<VaultException>(() => Open(ProtectionMode.AclOnly));

        Assert.Contains("TPM", error.Message);
        Assert.Equal("tpm", File.ReadAllText(Path.Combine(_dir, "mode")).Trim());
    }

    [Fact]
    public void AnAclOnlyVaultRecordsItsModeAndMayLaterUpgrade()
    {
        var first = Open(ProtectionMode.AclOnly);
        Assert.Equal(ProtectionMode.AclOnly, first.Mode);
        Assert.Equal("acl", File.ReadAllText(Path.Combine(_dir, "mode")).Trim());

        Assert.Equal(ProtectionMode.Tpm, Open(ProtectionMode.Tpm).Mode);
    }

    [Fact]
    public void ATamperedEntryIsRefusedNotReturned()
    {
        Open().Put("nuget-key", Canary);
        var path = Path.Combine(_dir, "vault.json");
        var json = File.ReadAllText(path);
        var marker = "\"ct\":\"";
        var at = json.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var flipped = json[at] == 'A' ? 'B' : 'A';
        File.WriteAllText(path, json[..at] + flipped + json[(at + 1)..]);

        Assert.Throws<VaultException>(() => Open().Get("nuget-key"));
    }

    [Fact]
    public void AnEntryMovedToAnotherNameIsRefused()
    {
        var vault = Open();
        vault.Put("low-risk", "harmless-1");
        vault.Put("prod-key", Canary);
        var path = Path.Combine(_dir, "vault.json");
        var json = File.ReadAllText(path);
        File.WriteAllText(path, json.Replace("\"low-risk\"", "\"tmp\"").Replace("\"prod-key\"", "\"low-risk\"").Replace("\"tmp\"", "\"prod-key\""));

        Assert.Throws<VaultException>(() => Open().Get("low-risk"));
    }

    [Fact]
    public void AVaultFromAnotherMachineCannotBeOpened()
    {
        Open(key: 0x11).Put("nuget-key", Canary);

        var error = Assert.Throws<VaultException>(() => Open(key: 0x22));

        Assert.DoesNotContain(Canary, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APassphraseSecretNeedsTheRightPassphrase()
    {
        var vault = Open();
        vault.Put("prod-key", Canary, "correct horse battery");

        Assert.True(vault.RequiresPassphrase("prod-key"));
        Assert.Equal(Canary, vault.Get("prod-key", "correct horse battery"));
        Assert.Throws<VaultException>(() => vault.Get("prod-key"));
        Assert.Throws<VaultException>(() => vault.Get("prod-key", "wrong passphrase"));
    }

    [Fact]
    public void APassphraseSecretIsNotOnDiskInTheClearEither()
    {
        Open().Put("prod-key", Canary, "correct horse battery");

        foreach (var file in Directory.EnumerateFiles(_dir))
        {
            var text = File.ReadAllText(file, Encoding.Latin1);
            Assert.DoesNotContain(Canary, text, StringComparison.Ordinal);
            Assert.DoesNotContain("correct horse battery", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ASecretWithoutAPassphraseIgnoresOne()
    {
        var vault = Open();
        vault.Put("nuget-key", Canary);

        Assert.False(vault.RequiresPassphrase("nuget-key"));
        Assert.Equal(Canary, vault.Get("nuget-key", "unused"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("..\\evil")]
    [InlineData("a/b")]
    [InlineData("{{secret:x}}")]
    public void ANameThatCouldBeAPathOrAPlaceholderIsRefused(string name)
    {
        var vault = Open();

        Assert.Throws<VaultException>(() => vault.Put(name, Canary));
        Assert.Throws<VaultException>(() => vault.Get(name));
    }

    [Fact]
    public void AMissingSecretIsAnErrorNotAnEmptyString()
    {
        var error = Assert.Throws<VaultException>(() => Open().Get("absent"));

        Assert.Contains("absent", error.Message);
    }

    [Fact]
    public void ARemovedSecretIsGone()
    {
        var vault = Open();
        vault.Put("nuget-key", Canary);

        Assert.True(vault.Remove("nuget-key"));
        Assert.False(vault.Remove("nuget-key"));
        Assert.Empty(vault.Names());
        Assert.Throws<VaultException>(() => vault.Get("nuget-key"));
    }

    [Fact]
    public void PuttingAgainReplacesTheValue()
    {
        var vault = Open();
        vault.Put("nuget-key", "old-value-1");
        vault.Put("nuget-key", Canary);

        Assert.Equal(Canary, vault.Get("nuget-key"));
        Assert.Single(vault.Names());
    }

    [Fact]
    public void AnErrorNeverCarriesTheValue()
    {
        var vault = Open();
        vault.Put("prod-key", Canary, "right-passphrase-1");

        var error = Assert.Throws<VaultException>(() => vault.Get("prod-key", "wrong-passphrase-1"));

        Assert.DoesNotContain(Canary, error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("wrong-passphrase-1", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAclOnlyVaultUpgradesToTpmByRewrappingItsKeyAndKeepsItsSecrets()
    {
        var old = new FakeProtector(ProtectionMode.AclOnly, 0x5A);
        var tpm = new FakeProtector(ProtectionMode.Tpm, 0x11);
        SecretVault.Open(_dir, old, _ => true).Put("nuget-key", Canary);
        SecretVault.Open(_dir, old, _ => true).Put("prod-key", "second-1", "correct horse battery");

        var upgraded = SecretVault.Open(_dir, tpm, _ => true, upgradeFrom: old);

        Assert.Equal(ProtectionMode.Tpm, upgraded.Mode);
        Assert.Equal(Canary, upgraded.Get("nuget-key"));
        Assert.Equal("second-1", upgraded.Get("prod-key", "correct horse battery"));
        Assert.Equal("tpm", File.ReadAllText(Path.Combine(_dir, "mode")).Trim());
        Assert.Equal(Canary, SecretVault.Open(_dir, tpm, _ => true).Get("nuget-key"));
        Assert.Throws<CryptographicException>(() => old.Unprotect(File.ReadAllBytes(Path.Combine(_dir, "vault.key"))));
    }

    [Fact]
    public void AfterTheUpgradeTheOldProtectorIsRefused()
    {
        var old = new FakeProtector(ProtectionMode.AclOnly, 0x5A);
        var tpm = new FakeProtector(ProtectionMode.Tpm, 0x11);
        SecretVault.Open(_dir, old, _ => true).Put("nuget-key", Canary);
        SecretVault.Open(_dir, tpm, _ => true, upgradeFrom: old);

        var error = Assert.Throws<VaultException>(() => SecretVault.Open(_dir, old, _ => true));

        Assert.Contains("TPM", error.Message);
    }

    [Fact]
    public void WithoutTheOldProtectorAnAclOnlyVaultCannotBeOpenedByTheTpmOne()
    {
        var old = new FakeProtector(ProtectionMode.AclOnly, 0x5A);
        SecretVault.Open(_dir, old, _ => true).Put("nuget-key", Canary);

        Assert.Throws<VaultException>(() => SecretVault.Open(_dir, new FakeProtector(ProtectionMode.Tpm, 0x11), _ => true));
    }

    [Fact]
    public void AnUpgradeThatStoppedAfterRewrappingTheKeyCompletesOnTheNextOpen()
    {
        var old = new FakeProtector(ProtectionMode.AclOnly, 0x5A);
        var tpm = new FakeProtector(ProtectionMode.Tpm, 0x11);
        SecretVault.Open(_dir, old, _ => true).Put("nuget-key", Canary);
        var dek = old.Unprotect(File.ReadAllBytes(Path.Combine(_dir, "vault.key")));
        File.WriteAllBytes(Path.Combine(_dir, "vault.key"), tpm.Protect(dek));

        var reopened = SecretVault.Open(_dir, tpm, _ => true, upgradeFrom: old);

        Assert.Equal(Canary, reopened.Get("nuget-key"));
        Assert.Equal("tpm", File.ReadAllText(Path.Combine(_dir, "mode")).Trim());
    }

    [Fact]
    public void AnUpgradeFromTheWrongOldProtectorFailsAndLeavesTheVaultAlone()
    {
        var old = new FakeProtector(ProtectionMode.AclOnly, 0x5A);
        SecretVault.Open(_dir, old, _ => true).Put("nuget-key", Canary);
        var before = File.ReadAllBytes(Path.Combine(_dir, "vault.key"));

        Assert.Throws<VaultException>(() => SecretVault.Open(_dir, new FakeProtector(ProtectionMode.Tpm, 0x11), _ => true, upgradeFrom: new FakeProtector(ProtectionMode.AclOnly, 0x77)));

        Assert.Equal(before, File.ReadAllBytes(Path.Combine(_dir, "vault.key")));
        Assert.Equal("acl", File.ReadAllText(Path.Combine(_dir, "mode")).Trim());
    }

    [Fact]
    public void TheMachineDpapiProtectorRoundTripsAndIsAclOnly()
    {
        var protector = new DpapiKeyProtector();
        var data = RandomNumberGenerator.GetBytes(32);

        var wrapped = protector.Protect(data);

        Assert.Equal(ProtectionMode.AclOnly, protector.Mode);
        Assert.NotEqual(data, wrapped);
        Assert.Equal(data, protector.Unprotect(wrapped));
    }
}
