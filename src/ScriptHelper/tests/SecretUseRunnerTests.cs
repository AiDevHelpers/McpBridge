using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretUseRunnerTests : IDisposable
{
    private const string Canary = "canary-Zq81vXp-4477";
    private const string Exe = @"C:\tools\nuget.exe";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "runner-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLauncher _launcher = new();
    private readonly List<SecretUseRequest> _asked = [];
    private bool _answer;

    public SecretUseRunnerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeLauncher : IChildLauncher
    {
        public List<(string Exe, IReadOnlyList<string> Args, string? Stdin, IReadOnlyDictionary<string, string>? Env)> Calls { get; } = [];

        public Func<string?, ChildResult> Respond { get; set; } = _ => new ChildResult(0, "ok", string.Empty, false);

        public ChildResult Run(string exePath, IReadOnlyList<string> args, string? workingDirectory, string? stdin, TimeSpan timeout, IReadOnlyDictionary<string, string>? environment = null)
        {
            Calls.Add((exePath, args, stdin, environment));
            return Respond(stdin);
        }
    }

    private sealed class FakeProtector : IKeyProtector
    {
        public ProtectionMode Mode => ProtectionMode.AclOnly;

        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();

        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    private sealed class FakePinner : IExecutablePinner
    {
        public string? Pin(string fullPath, PinKind kind) => kind + ":same";
    }

    private SecretUseRunner Runner(string delivery = "stdin", ISecretSource? first = null, SecretVault? vault = null)
    {
        vault ??= SecretVault.Open(Path.Combine(_dir, "vault"), new FakeProtector(), _ => true);
        if (!vault.Contains("nuget-key"))
            vault.Put("nuget-key", Canary);

        var json = "{\"secrets\":[{\"secret\":\"nuget-key\",\"executable\":\"nuget.exe\",\"pin\":\"hash\",\"args\":[\"push\",\"{{arg}}\"],\"hosts\":[\"api.nuget.org\"],\"delivery\":\"" + delivery + "\"}]}";
        var manifest = SecretManifestParser.Parse(json).Manifest!;
        var authorizer = new SecretUseAuthorizer(manifest, Path.Combine(_dir, "approvals"), new FakeSigner(), new VersionCounter(Path.Combine(_dir, "ver")), new FakePinner());
        Assert.True(authorizer.Approve(manifest.Entries[0], Exe, "p", @"C:\repo").Allowed);
        var sources = new List<ISecretSource>();
        if (first is not null)
            sources.Add(first);

        sources.Add(new VaultSecretSource(vault));
        return new SecretUseRunner(authorizer, new SecretResolver(sources), _launcher, request =>
        {
            _asked.Add(request);
            return _answer;
        }, _audit.Add);
    }

    private readonly List<string> _audit = [];

    [Fact]
    public void ARunIsAuditedWithNameTemplateAndDecisionButNeverTheValue()
    {
        _launcher.Respond = stdin => new ChildResult(0, "got " + stdin, string.Empty, false);

        Runner().Run(Request(), null, TimeSpan.FromSeconds(5));

        var line = Assert.Single(_audit);
        Assert.Contains("secret-use", line);
        Assert.Contains("allowed", line);
        Assert.Contains("secret=nuget-key", line);
        Assert.Contains("nuget.exe", line);
        Assert.Contains("push {{arg}}", line);
        Assert.Contains("host=api.nuget.org", line);
        Assert.Contains("delivery=stdin", line);
        Assert.Contains("source=vault", line);
        Assert.Contains("exit=0", line);
        Assert.DoesNotContain(Canary, line, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryDecisionPathIsAudited()
    {
        var runner = Runner();
        _answer = false;
        runner.Run(Request(args: ["delete", "x"]), null, TimeSpan.FromSeconds(5));
        _answer = true;
        runner.Run(Request(args: ["delete", "x"]), null, TimeSpan.FromSeconds(5));
        runner.Run(Request(exe: @"C:\Windows\System32\cmd.exe"), null, TimeSpan.FromSeconds(5));
        runner.Run(Request() with { Secret = "missing-key" }, null, TimeSpan.FromSeconds(5));

        Assert.Equal(4, _audit.Count);
        Assert.Contains("ask-denied", _audit[0]);
        Assert.Contains("ask-allowed-once", _audit[1]);
        Assert.Contains("denied", _audit[2]);
        Assert.Contains("not-found", _audit[3]);
    }

    [Fact]
    public void TheValueIsScrubbedEvenFromAnArgumentThatHappenedToCarryIt()
    {
        var runner = Runner();
        _answer = true;

        runner.Run(Request(args: ["push", Canary]), null, TimeSpan.FromSeconds(5));

        Assert.DoesNotContain(Canary, string.Concat(_audit), StringComparison.Ordinal);
    }

    [Fact]
    public void ALineBreakInAnArgumentCannotForgeAnAuditLine()
    {
        var runner = Runner();
        _answer = false;

        runner.Run(Request(args: ["push", "x\r\n2026-01-01 secret-use allowed secret=forged"]), null, TimeSpan.FromSeconds(5));

        var line = Assert.Single(_audit);
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
    }

    private static SecretUseRequest Request(string delivery = "stdin", string exe = Exe, string[]? args = null) =>
        new("p", @"C:\repo", "nuget-key", exe, args ?? ["push", "app.nupkg"], "api.nuget.org", delivery);

    [Fact]
    public void StdinDeliveryHandsTheValueToTheChildAndNothingElse()
    {
        var result = Runner().Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.Equal(SecretRunOutcome.Ran, result.Outcome);
        var call = Assert.Single(_launcher.Calls);
        Assert.Equal(Canary, call.Stdin);
        Assert.Null(call.Env);
        Assert.DoesNotContain(call.Args, a => a.Contains(Canary, StringComparison.Ordinal));
        Assert.Equal("vault", result.Source);
    }

    [Fact]
    public void ATemplateSubstitutesThePlaceholder()
    {
        Runner().Run(Request(), "key={{secret:nuget-key}}\r\n", TimeSpan.FromSeconds(5));

        Assert.Equal("key=" + Canary + "\r\n", _launcher.Calls[0].Stdin);
    }

    [Fact]
    public void EnvironmentDeliveryHandsTheValueAsAVariableOnly()
    {
        var result = Runner("env:NUGET_API_KEY").Run(Request("env:NUGET_API_KEY"), null, TimeSpan.FromSeconds(5));

        Assert.Equal(SecretRunOutcome.Ran, result.Outcome);
        var call = Assert.Single(_launcher.Calls);
        Assert.Null(call.Stdin);
        Assert.Equal(Canary, call.Env!["NUGET_API_KEY"]);
    }

    [Fact]
    public void APlaceholderForAnotherSecretOrWithEnvironmentDeliveryIsDenied()
    {
        var stdinRunner = Runner();
        Assert.Equal(SecretRunOutcome.Denied, stdinRunner.Run(Request(), "{{secret:other-key}}", TimeSpan.FromSeconds(5)).Outcome);

        var envRunner = Runner("env:NUGET_API_KEY");
        Assert.Equal(SecretRunOutcome.Denied, envRunner.Run(Request("env:NUGET_API_KEY"), "{{secret:nuget-key}}", TimeSpan.FromSeconds(5)).Outcome);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public void TheValueIsScrubbedFromOutputInEveryFormBeforeItIsReturned()
    {
        _launcher.Respond = _ => new ChildResult(
            0,
            "raw " + Canary + " b64 " + Convert.ToBase64String(Encoding.UTF8.GetBytes("x" + Canary)),
            "err " + Uri.EscapeDataString(Canary) + " " + Convert.ToHexString(Encoding.UTF8.GetBytes(Canary)),
            false);

        var result = Runner().Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.DoesNotContain(Canary, result.StdOut + result.StdErr, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(Canary))[4..^4], result.StdOut, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexString(Encoding.UTF8.GetBytes(Canary)), result.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueSplitByTheOutputCapIsScrubbedBeforeTheCut()
    {
        var filler = new string('a', DeElevatedLauncher.MaxOutputChars - 5);
        _launcher.Respond = _ => new ChildResult(0, filler + Canary + "tail", string.Empty, false);

        var result = Runner().Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.True(result.StdOut.Length <= DeElevatedLauncher.MaxOutputChars);
        Assert.DoesNotContain(Canary[..4], result.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public void ATimeoutStillScrubsWhatTheChildPrinted()
    {
        _launcher.Respond = _ => new ChildResult(1, "partial " + Canary, string.Empty, true);

        var result = Runner().Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.True(result.TimedOut);
        Assert.DoesNotContain(Canary, result.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public void ACrashDoesNotCarryTheValueInItsReason()
    {
        _launcher.Respond = _ => throw new InvalidOperationException("could not start with " + Canary);

        var result = Runner().Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.Equal(SecretRunOutcome.Failed, result.Outcome);
        Assert.DoesNotContain(Canary, result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void NothingTheRunnerReturnsContainsTheValue()
    {
        _launcher.Respond = stdin => new ChildResult(0, "got " + stdin, "also " + stdin, false);

        var result = Runner().Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Fact]
    public void AUseWithNoApprovalAsksAndANoOrAnErrorIsADenial()
    {
        var runner = Runner();
        var unapproved = Request(args: ["delete", "app.nupkg"]);

        _answer = false;
        Assert.Equal(SecretRunOutcome.Denied, runner.Run(unapproved, null, TimeSpan.FromSeconds(5)).Outcome);
        Assert.Single(_asked);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public void AYesRunsOnceAndTheNextUseAsksAgain()
    {
        var runner = Runner();
        var unapproved = Request(args: ["delete", "app.nupkg"]);

        _answer = true;
        Assert.Equal(SecretRunOutcome.Ran, runner.Run(unapproved, null, TimeSpan.FromSeconds(5)).Outcome);
        Assert.Equal(SecretRunOutcome.Ran, runner.Run(unapproved, null, TimeSpan.FromSeconds(5)).Outcome);

        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public void AnInterpreterIsDeniedWithoutAskingAnyone()
    {
        _answer = true;

        var result = Runner().Run(Request(exe: @"C:\Windows\System32\cmd.exe"), null, TimeSpan.FromSeconds(5));

        Assert.Equal(SecretRunOutcome.Denied, result.Outcome);
        Assert.Empty(_asked);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public void ASecretInNoSourceFailsAndIsNeverTakenFromTheEnvironment()
    {
        Environment.SetEnvironmentVariable("missing-key", "from-the-environment");
        try
        {
            var runner = Runner();
            var request = Request() with { Secret = "missing-key" };

            var result = runner.Run(request, null, TimeSpan.FromSeconds(5));

            Assert.NotEqual(SecretRunOutcome.Ran, result.Outcome);
            Assert.Empty(_launcher.Calls);
        }
        finally
        {
            Environment.SetEnvironmentVariable("missing-key", null);
        }
    }

    [Fact]
    public void UserSecretsWinOverTheVaultAndAreReportedAsPlaintext()
    {
        var file = Path.Combine(_dir, "secrets.json");
        File.WriteAllText(file, "{\"nuget-key\":\"from-user-secrets\"}");

        var result = Runner(first: new UserSecretsSource(file)).Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.Equal("user-secrets", result.Source);
        Assert.Equal("from-user-secrets", _launcher.Calls[0].Stdin);
    }

    [Fact]
    public void AVaultSecretThatNeedsAPassphraseFailsWithoutOne()
    {
        var vault = SecretVault.Open(Path.Combine(_dir, "vault"), new FakeProtector(), _ => true);
        vault.Put("nuget-key", Canary, "correct horse battery");

        var result = Runner(vault: vault).Run(Request(), null, TimeSpan.FromSeconds(5));

        Assert.Equal(SecretRunOutcome.NotFound, result.Outcome);
        Assert.Empty(_launcher.Calls);
        Assert.DoesNotContain(Canary, result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void UserSecretsReadsNestedKeysAndIgnoresAMissingOrBrokenFile()
    {
        var file = Path.Combine(_dir, "nested.json");
        File.WriteAllText(file, "{\"Nuget\":{\"ApiKey\":\"nested-value\"}}");

        Assert.Equal("nested-value", new UserSecretsSource(file).TryGet("Nuget:ApiKey"));
        Assert.Null(new UserSecretsSource(file).TryGet("Nuget:Other"));
        Assert.Null(new UserSecretsSource(Path.Combine(_dir, "absent.json")).TryGet("x"));
        File.WriteAllText(file, "not json");
        Assert.Null(new UserSecretsSource(file).TryGet("x"));
    }

    [Theory]
    [InlineData("..\\evil")]
    [InlineData("a/b")]
    [InlineData("")]
    public void AUserSecretsIdThatIsAPathIsRefused(string id)
    {
        Assert.Throws<ArgumentException>(() => UserSecretsSource.PathFor(id));
    }

    [RequiresInteractiveShellFact]
    public void TheRealLauncherPassesAnEnvironmentVariableToTheChild()
    {
        var launcher = new DeElevatedLauncher();

        var result = launcher.Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), ["/c", "set"], null, null, TimeSpan.FromSeconds(20), new Dictionary<string, string> { ["AIDEV_INJECTED"] = "value-1" });

        Assert.Contains("AIDEV_INJECTED=value-1", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("USERNAME=", result.StdOut, StringComparison.OrdinalIgnoreCase);
    }
}
