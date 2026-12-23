using System.IO.Pipes;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretsHelperTests : IDisposable
{
    private const string Canary = "canary-Helper-7741";

    private readonly string _data = Directory.CreateTempSubdirectory("secrets-helper-").FullName;

    public void Dispose() => Directory.Delete(_data, recursive: true);

    private sealed class FakeProtector : IKeyProtector
    {
        public ProtectionMode Mode => ProtectionMode.AclOnly;

        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();

        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    private sealed class NoPinner : IExecutablePinner
    {
        public string? Pin(string executablePath, PinKind kind) => "pin";
    }

    private SecretsAdmin Admin() => new(
        SecretVault.Open(Path.Combine(_data, "vault"), new FakeProtector(), _ => true), SecretsPaths.Under(_data), () => [],
        new AclOnlyApprovalSigner(), new VersionCounter(Path.Combine(_data, "versions")), new NoPinner(), _ => { });

    private static string PipeName() => "AiDevHelpers.Test.Secrets." + Guid.NewGuid().ToString("N");

    private static string Self => Environment.ProcessPath!;

    private static async Task<(SecretsReply? Server, bool Handled)> Exchange(SecretsPayload payload, int expectedClient, string expectedImage, Func<SecretsPayload, SecretsReply> handle)
    {
        var name = PipeName();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var server = SecretsPipe.Create(name);
        var serving = SecretsPipe.ServeAsync(server, () => expectedClient, payload, limit.Token);
        var handled = SecretsPipe.Answer(name, expectedImage, handle, TimeSpan.FromSeconds(5));
        return (await serving, handled);
    }

    [Fact]
    public async Task TheValueReachesTheHelperAndTheReplyComesBack()
    {
        string? seen = null;
        var (reply, handled) = await Exchange(new SecretsPayload(Value: Canary), Environment.ProcessId, Self, p =>
        {
            seen = p.Value;
            return new SecretsReply(true, "stored");
        });

        Assert.True(handled);
        Assert.Equal(Canary, seen);
        Assert.Equal("stored", reply!.Message);
    }

    [Fact]
    public async Task AClientThatIsNotTheStartedHelperGetsNothing()
    {
        var called = false;
        var (reply, handled) = await Exchange(new SecretsPayload(Value: Canary), Environment.ProcessId + 1, Self, _ =>
        {
            called = true;
            return new SecretsReply(true, "no");
        });

        Assert.Null(reply);
        Assert.False(handled);
        Assert.False(called);
    }

    [Fact]
    public async Task AServerThatIsNotTheTrayIsNotAnswered()
    {
        var called = false;
        var (reply, handled) = await Exchange(new SecretsPayload(Value: Canary), Environment.ProcessId, @"C:\Program Files\AiDevHelpers\AiDevHelpers.Tray.exe", _ =>
        {
            called = true;
            return new SecretsReply(true, "no");
        });

        Assert.Null(reply);
        Assert.False(handled);
        Assert.False(called);
    }

    [Fact]
    public void ASecondServerCannotTakeTheName()
    {
        var name = PipeName();
        using var first = SecretsPipe.Create(name);

        Assert.ThrowsAny<Exception>(() => SecretsPipe.Create(name));
    }

    [Fact]
    public void PutExportRestoreAndRemoveRunThroughTheVerbs()
    {
        const string Passphrase = "export-passphrase-1";

        Assert.True(SecretsVerbs.Run(Admin(), ["put", "nuget-key"], new SecretsPayload(Value: Canary)).Ok);
        var export = SecretsVerbs.Run(Admin(), ["export"], new SecretsPayload(Passphrase: Passphrase));
        Assert.True(export.Ok);
        Assert.True(SecretsVerbs.Run(Admin(), ["remove", "nuget-key"], new SecretsPayload()).Ok);
        Assert.True(SecretsVerbs.Run(Admin(), ["restore"], new SecretsPayload(Passphrase: Passphrase, Blob: export.Blob)).Ok);
        Assert.Equal("nuget-key", Assert.Single(SecretsIndex.Read(SecretsPaths.Under(_data).Index)!.Secrets).Name);
    }

    [Theory]
    [InlineData("put")]
    [InlineData("put", "bad name")]
    [InlineData("nonsense")]
    [InlineData("approve", "p")]
    public void ABadRequestIsRefusedWithoutTheValue(params string[] args)
    {
        var reply = SecretsVerbs.Run(Admin(), args, new SecretsPayload(Value: Canary));

        Assert.False(reply.Ok);
        Assert.DoesNotContain(Canary, reply.Message, StringComparison.Ordinal);
    }
}
