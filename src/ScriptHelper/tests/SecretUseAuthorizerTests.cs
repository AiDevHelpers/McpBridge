using System.Text.RegularExpressions;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretUseAuthorizerTests : IDisposable
{
    private const string ProjectId = "proj-a";
    private const string ProjectRoot = @"C:\repo";
    private const string Exe = @"C:\tools\nuget.exe";
    private const string Host = "api.nuget.org";

    private const string ManifestJson = "{\"secrets\":[{\"secret\":\"nuget-key\",\"executable\":\"nuget.exe\",\"pin\":\"hash\",\"args\":[\"push\",\"{{arg}}\"],\"hosts\":[\"api.nuget.org\"],\"delivery\":\"stdin\"}]}";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "secretuse-" + Guid.NewGuid().ToString("N"));
    private readonly FakeSigner _signer = new();
    private readonly FakePinner _pinner = new();
    private readonly VersionCounter _versions;
    private readonly SecretManifest _manifest = SecretManifestParser.Parse(ManifestJson).Manifest!;

    public SecretUseAuthorizerTests()
    {
        Directory.CreateDirectory(_dir);
        _versions = new VersionCounter(Path.Combine(_dir, "ver"));
        _pinner.Content[Exe] = "build-1";
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakePinner : IExecutablePinner
    {
        public Dictionary<string, string?> Content { get; } = [];

        public string? Pin(string fullPath, PinKind kind) =>
            Content.TryGetValue(fullPath, out var content) && content is not null ? kind + ":" + content : null;
    }

    private SecretUseAuthorizer Authorizer(SecretManifest? manifest = null) =>
        new(manifest ?? _manifest, Path.Combine(_dir, "approvals"), _signer, _versions, _pinner);

    private static SecretUseRequest Request(string exe = Exe, string[]? args = null, string host = Host, string delivery = "stdin", string secret = "nuget-key", string root = ProjectRoot) =>
        new(ProjectId, root, secret, exe, args ?? ["push", "app.1.0.nupkg"], host, delivery);

    private SecretUseAuthorizer Approved()
    {
        var authorizer = Authorizer();
        Assert.True(authorizer.Approve(_manifest.Entries[0], Exe, ProjectId, ProjectRoot).Allowed);
        return authorizer;
    }

    [Fact]
    public void AnApprovedUseThatMatchesRunsWithoutAPrompt()
    {
        var decision = Approved().Authorize(Request());

        Assert.Equal(SecretUseKind.Allow, decision.Kind);
        Assert.Equal("nuget-key", decision.Entry!.Secret);
    }

    [Fact]
    public void AMatchingUseWithNoApprovalAsksNeverAllows()
    {
        var decision = Authorizer().Authorize(Request());

        Assert.Equal(SecretUseKind.Ask, decision.Kind);
    }

    [Theory]
    [InlineData("other-secret", "nuget.exe", "api.nuget.org", "stdin", "push")]
    [InlineData("nuget-key", "nuget.exe", "evil.example", "stdin", "push")]
    [InlineData("nuget-key", "nuget.exe", "api.nuget.org", "env:NUGET_KEY", "push")]
    [InlineData("nuget-key", "nuget.exe", "api.nuget.org", "stdin", "delete")]
    public void AUseOutsideTheManifestAsksEvenWhenAnApprovalExists(string secret, string exe, string host, string delivery, string verb)
    {
        var authorizer = Approved();
        _pinner.Content[@"C:\tools\" + exe] = "build-1";

        var decision = authorizer.Authorize(Request(@"C:\tools\" + exe, [verb, "app.nupkg"], host, delivery, secret));

        Assert.Equal(SecretUseKind.Ask, decision.Kind);
    }

    [Fact]
    public void AChangedExecutableInvalidatesTheApproval()
    {
        var authorizer = Approved();
        _pinner.Content[Exe] = "build-2";

        var decision = authorizer.Authorize(Request());

        Assert.Equal(SecretUseKind.Ask, decision.Kind);
        Assert.Contains("executable", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnExecutableThatCannotBePinnedAsks()
    {
        var authorizer = Approved();
        _pinner.Content[Exe] = null;

        Assert.Equal(SecretUseKind.Ask, authorizer.Authorize(Request()).Kind);
    }

    [Fact]
    public void AnExecutableThatCannotBePinnedCannotBeApproved()
    {
        _pinner.Content[Exe] = null;

        Assert.False(Authorizer().Approve(_manifest.Entries[0], Exe, ProjectId, ProjectRoot).Allowed);
    }

    [Fact]
    public void AnApprovalDoesNotCarryToAnotherCheckout()
    {
        var authorizer = Approved();

        Assert.Equal(SecretUseKind.Ask, authorizer.Authorize(Request(root: @"C:\other-checkout")).Kind);
    }

    [Fact]
    public void AChangedManifestEntryNeedsANewApproval()
    {
        Approved();
        var changed = SecretManifestParser.Parse(ManifestJson.Replace("api.nuget.org\"]", "api.nuget.org\",\"x.example\"]")).Manifest!;

        var decision = Authorizer(changed).Authorize(Request());

        Assert.Equal(SecretUseKind.Ask, decision.Kind);
    }

    [Fact]
    public void ATamperedApprovalFileAsks()
    {
        var authorizer = Approved();
        var file = Directory.EnumerateFiles(Path.Combine(_dir, "approvals"), "*.json").Single();
        File.WriteAllText(file, File.ReadAllText(file).Replace("build-1", "build-9"));

        Assert.Equal(SecretUseKind.Ask, authorizer.Authorize(Request()).Kind);
    }

    [Fact]
    public void AReplayedOlderApprovalIsRefusedAfterARevoke()
    {
        var authorizer = Approved();
        var file = Directory.EnumerateFiles(Path.Combine(_dir, "approvals"), "*.json").Single();
        var saved = File.ReadAllText(file);

        authorizer.Revoke(_manifest.Entries[0], ProjectId);
        File.WriteAllText(file, saved);

        Assert.Equal(SecretUseKind.Ask, authorizer.Authorize(Request()).Kind);
    }

    [Fact]
    public void ARevokedApprovalAsksAgainAndCanBeGrantedAgain()
    {
        var authorizer = Approved();
        authorizer.Revoke(_manifest.Entries[0], ProjectId);
        Assert.Equal(SecretUseKind.Ask, authorizer.Authorize(Request()).Kind);

        Assert.True(authorizer.Approve(_manifest.Entries[0], Exe, ProjectId, ProjectRoot).Allowed);
        Assert.Equal(SecretUseKind.Allow, authorizer.Authorize(Request()).Kind);
    }

    [Theory]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe")]
    [InlineData(@"C:\Python312\python.exe")]
    public void AnInterpreterIsDeniedOutrightNotAsked(string exe)
    {
        var decision = Approved().Authorize(Request(exe));

        Assert.Equal(SecretUseKind.Deny, decision.Kind);
    }

    [Theory]
    [InlineData("nuget.exe")]
    [InlineData(@".\nuget.exe")]
    public void ARelativeExecutablePathIsDenied(string exe)
    {
        Assert.Equal(SecretUseKind.Deny, Approved().Authorize(Request(exe)).Kind);
    }

    [Fact]
    public void ASecretPlaceholderInAnArgumentIsDenied()
    {
        var decision = Approved().Authorize(Request(args: ["push", "{{secret:nuget-key}}"]));

        Assert.Equal(SecretUseKind.Deny, decision.Kind);
    }

    [Fact]
    public void ABadSecretNameOrDeliveryIsDenied()
    {
        var authorizer = Approved();

        Assert.Equal(SecretUseKind.Deny, authorizer.Authorize(Request(secret: "..\\x")).Kind);
        Assert.Equal(SecretUseKind.Deny, authorizer.Authorize(Request(delivery: "env:PATH")).Kind);
    }

    [Fact]
    public void AllowAllFolderAllowAndUserAllowNeverLetASecretThrough()
    {
        var approvals = Path.Combine(_dir, "other-approvals");
        Directory.CreateDirectory(approvals);
        AllowAllStore.Save(Path.Combine(approvals, "allowall.json"), new AllowAllApproval(ProjectId, ProjectRoot, 9, "HASH", ""), _signer);
        FolderAllowStore.Save(approvals, @"C:\**", _signer, _versions);
        UserAllowStore.Save(
            Path.Combine(approvals, "user.json"),
            new UserAllowDocument(ProjectId, ProjectRoot, 9, [new UserAllowEntry("nuget.exe", ["push", "app.1.0.nupkg"], "fp")], ""),
            _signer);

        var decision = Authorizer().Authorize(Request());

        Assert.Equal(SecretUseKind.Ask, decision.Kind);
    }

    [Fact]
    public void TheSecretPathNeverReferencesTheOtherApprovalStores()
    {
        var folder = SourceFolder();
        foreach (var file in new[] { "SecretUseAuthorizer.cs", "SecretApprovalStore.cs" })
        {
            var code = string.Join('\n', File.ReadAllLines(Path.Combine(folder, file)).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            Assert.DoesNotMatch(new Regex("AllowAll|FolderAllow|UserAllow|AlwaysAllow|(?<!Secret)ApprovalStore\\.", RegexOptions.IgnoreCase), code);
        }
    }

    private static string SourceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "ScriptHelper", "src");
            if (File.Exists(Path.Combine(candidate, "SecretUseAuthorizer.cs")))
                return candidate;
        }

        throw new InvalidOperationException("ScriptHelper sources not found above the test output folder.");
    }
}
