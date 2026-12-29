using AiDevHelpers.Common;
using System.Security.Cryptography;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretsAdminTests : IDisposable
{
    private const string Canary = "canary-Admin-9931";

    private const string Manifest = "{\"secrets\":[{\"secret\":\"nuget-key\",\"executable\":\"nuget.exe\",\"pin\":\"hash\",\"args\":[\"push\"],\"hosts\":[\"api.nuget.org\"]}]}";

    private readonly string _data = Directory.CreateTempSubdirectory("secrets-admin-").FullName;
    private readonly string _repo = Directory.CreateTempSubdirectory("secrets-repo-").FullName;

    public SecretsAdminTests()
    {
        Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_repo, ".aidevhelpers", "secrets.json"), Manifest);
    }

    public void Dispose()
    {
        Directory.Delete(_data, recursive: true);
        Directory.Delete(_repo, recursive: true);
    }

    private sealed class FakeProtector : IKeyProtector
    {
        public ProtectionMode Mode => ProtectionMode.AclOnly;

        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();

        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    private sealed class FakePinner : IExecutablePinner
    {
        public string? Pin(string executablePath, PinKind kind) => "pin-1";
    }

    private SecretsPaths Paths => SecretsPaths.Under(_data);

    private SecretVault Vault() => SecretVault.Open(Paths.Vault, new FakeProtector(), _ => true);

    private SecretsAdmin Admin() => new(
        Vault(), Paths, () => [new SecretsProject("proj-1", _repo)], new AclOnlyApprovalSigner(),
        new VersionCounter(Path.Combine(_data, "versions")), new FakePinner(), line => AuditLog.Append(Paths.AuditLog, DateTime.UtcNow, line));

    private string EntryHash => SecretManifestLoader.Load(_repo).Manifest!.Entries[0].Hash();

    [Fact]
    public void TheIndexListsNamesUsesAndAuditButNeverAValue()
    {
        var admin = Admin();
        admin.Put("nuget-key", Canary);

        var index = SecretsIndex.Read(Paths.Index)!;

        Assert.Equal("nuget-key", Assert.Single(index.Secrets).Name);
        Assert.False(index.Secrets[0].Passphrase);
        Assert.False(Assert.Single(index.Uses).Approved);
        Assert.Contains(index.Audit, l => l.Contains("secret-admin put secret=nuget-key", StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, File.ReadAllText(Paths.Index), StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, File.ReadAllText(Paths.AuditLog), StringComparison.Ordinal);
    }

    [Fact]
    public void ApproveAndRevokeShowInTheIndex()
    {
        var admin = Admin();

        Assert.True(admin.Approve("proj-1", EntryHash, @"C:\Tools\nuget.exe").Allowed);
        Assert.True(Assert.Single(SecretsIndex.Read(Paths.Index)!.Uses).Approved);

        Assert.True(admin.Revoke("proj-1", EntryHash).Allowed);
        Assert.False(Assert.Single(SecretsIndex.Read(Paths.Index)!.Uses).Approved);
    }

    [Fact]
    public void ApproveRefusesAnEntryThatChangedSinceItWasShown()
    {
        var seen = EntryHash;
        File.WriteAllText(Path.Combine(_repo, ".aidevhelpers", "secrets.json"), Manifest.Replace("api.nuget.org", "evil.example"));

        var result = Admin().Approve("proj-1", seen, @"C:\Tools\nuget.exe");

        Assert.False(result.Allowed);
        Assert.False(Assert.Single(SecretsIndex.Read(Paths.Index)?.Uses ?? Admin().WriteIndex().Uses).Approved);
    }

    [Fact]
    public void RemoveDropsTheName()
    {
        var admin = Admin();
        admin.Put("nuget-key", Canary);

        Assert.True(admin.Remove("nuget-key"));
        Assert.Empty(SecretsIndex.Read(Paths.Index)!.Secrets);
    }

    [Fact]
    public void TwoVaultsOpenedBeforeAnyKeyShareOneDataKey()
    {
        var first = Vault();
        var second = Vault();

        first.Put("a", Canary);
        second.Put("b", "other-value");

        Assert.Equal(Canary, Vault().Get("a"));
        Assert.Equal("other-value", Vault().Get("b"));
    }

    [Fact]
    public void AnAuditLineCannotForgeASecondLine()
    {
        AuditLog.Append(Paths.AuditLog, DateTime.UtcNow, "denied script=a\r\n2030-01-01 secret-use allowed");

        Assert.Single(File.ReadAllLines(Paths.AuditLog));
    }

    [Fact]
    public void ThePrivateAclGivesUsersNothing()
    {
        Assert.True(AdminOnlyDirectory.IsPrivate(AdminOnlyDirectory.BuildPrivateSecurity()));
        Assert.False(AdminOnlyDirectory.IsPrivate(AdminOnlyDirectory.BuildSecurity()));
    }
}
