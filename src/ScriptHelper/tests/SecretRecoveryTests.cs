using System.Text;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretRecoveryTests : IDisposable
{
    private const string Canary = "canary-Recovery-5521";
    private const string Passphrase = "export-passphrase-1";
    private const string Sealed = "entry-passphrase";

    private readonly string _dir = Directory.CreateTempSubdirectory("secret-recovery-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeProtector(byte key) : IKeyProtector
    {
        public ProtectionMode Mode => ProtectionMode.AclOnly;

        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ key)).ToArray();

        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    private SecretVault Vault(string name, byte key = 0x5A) => SecretVault.Open(Path.Combine(_dir, name), new FakeProtector(key), _ => true);

    private byte[] Export()
    {
        var vault = Vault("old");
        vault.Put("plain", Canary);
        vault.Put("sealed", "sealed-value", Sealed);
        return vault.Export(Passphrase);
    }

    [Fact]
    public async Task APutWaitsOutAReaderThatBrieflyHoldsTheFiles()
    {
        var vault = Vault("held");
        vault.Put("first", "one");
        // What a virus scanner does to a file just written: it is open without delete sharing, so it cannot be replaced yet.
        var held = Directory.GetFiles(Path.Combine(_dir, "held")).Select(f => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read)).ToList();
        var release = Task.Delay(300).ContinueWith(_ => held.ForEach(s => s.Dispose()), TaskScheduler.Default);

        try
        {
            vault.Put("second", "two");
        }
        finally
        {
            await release;
        }

        Assert.Equal("two", vault.Get("second"));
    }

    [Fact]
    public void AnExportRestoresOnAnotherMachine()
    {
        var blob = Export();
        var restored = Vault("new", key: 0x33);

        Assert.Equal(2, restored.Import(blob, Passphrase));
        Assert.Equal(Canary, restored.Get("plain"));
        Assert.Equal("sealed-value", restored.Get("sealed", Sealed));
        Assert.True(restored.RequiresPassphrase("sealed"));
        Assert.DoesNotContain(Canary, Encoding.UTF8.GetString(blob), StringComparison.Ordinal);
    }

    [Fact]
    public void AWrongPassphraseRestoresNothing()
    {
        var blob = Export();
        var restored = Vault("new");

        var error = Assert.Throws<VaultException>(() => restored.Import(blob, "not-the-passphrase"));

        Assert.DoesNotContain(Canary, error.Message, StringComparison.Ordinal);
        Assert.Empty(restored.Names());
    }

    [Theory]
    [InlineData("\"iterations\":600000", "\"iterations\":600001")]
    [InlineData("\"iterations\":600000", "\"iterations\":2000000000")]
    [InlineData("\"iterations\":600000", "\"iterations\":1")]
    public void AChangedHeaderIsRefused(string from, string to)
    {
        var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Export()).Replace(from, to));

        Assert.Throws<VaultException>(() => Vault("new").Import(changed, Passphrase));
    }

    [Fact]
    public void AShortExportPassphraseIsRefused() => Assert.Throws<VaultException>(() => Vault("old").Export("elevenchars"));

    [Fact]
    public void RemovingAUserSecretLeavesTheOthers()
    {
        var path = Path.Combine(_dir, "secrets.json");
        File.WriteAllText(path, "{\"Nuget\":{\"Key\":\"" + Canary + "\",\"Url\":\"u\"},\"Flat:Key\":\"f\"}");
        var source = new UserSecretsSource(path);

        Assert.True(source.Remove("Nuget:Key"));
        Assert.True(source.Remove("flat:key"));

        Assert.Null(source.TryGet("Nuget:Key"));
        Assert.Null(source.TryGet("Flat:Key"));
        Assert.Equal("u", source.TryGet("Nuget:Url"));
        Assert.DoesNotContain(Canary, File.ReadAllText(path), StringComparison.Ordinal);
        Assert.False(source.Remove("Nuget:Key"));
    }
}
