using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretUseBrokerTests : IDisposable
{
    private const string Canary = "canary-Broker-6624";

    private readonly string _dir = Directory.CreateTempSubdirectory("secret-broker-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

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

    private sealed class Echo : IChildLauncher
    {
        public ChildResult Run(string exePath, IReadOnlyList<string> args, string? workingDirectory, string? stdin, TimeSpan timeout, IReadOnlyDictionary<string, string>? environment = null) =>
            new(0, "echo " + stdin + " marker-to-redact", string.Empty, false);
    }

    private SecretUseService Service(List<string> audit)
    {
        Directory.CreateDirectory(Path.Combine(_dir, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_dir, ".aidevhelpers", "secrets.json"), "{\"secrets\":[]}");
        var vault = SecretVault.Open(Path.Combine(_dir, "vault"), new FakeProtector(), _ => true);
        vault.Put("nuget-key", Canary);
        return new SecretUseService(
            () => vault, Path.Combine(_dir, "approvals"), new AclOnlyApprovalSigner(), new VersionCounter(Path.Combine(_dir, "ver")),
            new NoPinner(), new Echo(), _ => true, text => text.Replace("marker-to-redact", "[redacted]"), audit.Add);
    }

    private static string[] Args(params string[] rest) => [@"C:\tools\nuget.exe", "api.nuget.org", "stdin", .. rest];

    [Fact]
    public void AnAllowedOnceUseRunsAndTheReplyHoldsNoValue()
    {
        var audit = new List<string>();

        var response = Service(audit).Handle(new ProjectEntry("p", _dir, "sid"), "nuget-key", Args("push"));

        Assert.True(response.Ok, response.Reason);
        Assert.DoesNotContain(Canary, response.Stdout, StringComparison.Ordinal);
        Assert.Contains("[redacted]", response.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(audit, l => l.Contains(Canary, StringComparison.Ordinal));
        Assert.Contains(audit, l => l.Contains("secret-use ask-allowed-once", StringComparison.Ordinal));
    }

    [Fact]
    public void AnArgumentTooLongToShowIsDenied()
    {
        var response = Service([]).Handle(new ProjectEntry("p", _dir, "sid"), "nuget-key", Args(new string('a', SecretPromptText.MaxFieldChars + 1)));

        Assert.False(response.Ok);
    }

    [Fact]
    public void TooFewArgumentsAreRefused() =>
        Assert.False(Service([]).Handle(new ProjectEntry("p", _dir, "sid"), "nuget-key", ["x"]).Ok);
}
