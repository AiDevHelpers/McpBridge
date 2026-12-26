using System.Text;
using AiDevHelpers.Common.Contracts;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

internal sealed class FakeRunner : IScriptRunner
{
    public List<(string Path, IReadOnlyList<string> Args, string ContentAtRun)> Runs { get; } = new();

    public ScriptRunResult Run(string scriptPath, IReadOnlyList<string> args, TimeSpan timeout)
    {
        var content = File.ReadAllText(scriptPath);
        Runs.Add((scriptPath, args, content));
        return new ScriptRunResult(0, "out", "", false);
    }
}

internal sealed class FakeVisible : IVisibleScriptRunner
{
    public List<(string Path, IReadOnlyList<string> Args, string ContentAtRun)> Runs { get; } = new();

    public ScriptRunResult RunVisible(string scriptPath, IReadOnlyList<string> args, TimeSpan timeout)
    {
        Runs.Add((scriptPath, args, File.ReadAllText(scriptPath)));
        return new ScriptRunResult(0, "transcript", "", false);
    }
}

internal sealed class FakeOpenRunner : IOpenSolutionRunner
{
    public List<(string Solution, string Edition)> Calls { get; } = new();

    public ScriptRunResult Open(string solutionPath, string edition)
    {
        Calls.Add((solutionPath, edition));
        return new ScriptRunResult(0, "opened", "", false);
    }
}

public sealed class OpenSolutionProcessRunnerTests
{
    [Fact]
    public void A_missing_command_is_reported_as_not_installed()
    {
        var runner = new OpenSolutionProcessRunner(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid() + ".exe"), TimeSpan.FromSeconds(5));

        var result = runner.Open(@"C:\repo\App.sln", "Normal");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("not installed", result.Stderr);
    }
}

public sealed class OpenSolutionRequestTests : IDisposable
{
    private const string Owner = "S-1-5-21-1111111111-2222222222-3333333333-1001";

    private readonly string _base = Path.Combine(Path.GetTempPath(), "sh-open-" + Guid.NewGuid());
    private readonly string _root;
    private readonly FakeOpenRunner _open = new();
    private readonly ScriptHelperConfig _config;
    private readonly ProjectRegistry _registry;

    public OpenSolutionRequestTests()
    {
        _root = Path.Combine(_base, "repo");
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        File.WriteAllText(Path.Combine(_root, "src", "App.sln"), string.Empty);
        var data = Path.Combine(_base, "data");
        _config = new ScriptHelperConfig(data);
        _registry = new ProjectRegistry(_config.RegistryPath, new FakeElevation(true), new FakeVolumes(), @"C:\Users\tester", currentUserSid: () => Owner);
        _registry.Register(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_base)) Directory.Delete(_base, recursive: true);
    }

    private RequestHandler Handler() => new(
        _registry, new FakeSigner(), new VersionCounter(_config.VersionsDirectory), _config, new FakeInspector(), new FakeInterpreter(),
        new FakeRunner(), Path.Combine(_base, "staging"), _ => { }, openRunner: _open);

    private BrokerRequest Open(string solution, string edition) =>
        new(_root, string.Empty, [solution, edition], Owner, BrokerRequest.OpenKind);

    [Fact]
    public void A_registered_repos_solution_is_opened_with_its_edition()
    {
        var response = Handler().Handle(Open(Path.Combine(_root, "src", "App.sln"), "Insiders"));

        Assert.True(response.Ok);
        Assert.Single(_open.Calls);
        Assert.Equal(("Insiders"), _open.Calls[0].Edition);
    }

    [Fact]
    public void A_solution_outside_the_registered_repo_is_refused()
    {
        var elsewhere = Path.Combine(_base, "elsewhere", "App.sln");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        File.WriteAllText(elsewhere, string.Empty);

        var response = Handler().Handle(Open(elsewhere, "Normal"));

        Assert.False(response.Ok);
        Assert.Empty(_open.Calls);
    }

    [Fact]
    public void A_missing_solution_is_refused()
    {
        var response = Handler().Handle(Open(Path.Combine(_root, "src", "Missing.sln"), "Normal"));

        Assert.False(response.Ok);
        Assert.Empty(_open.Calls);
    }

    [Fact]
    public void An_unknown_edition_is_refused()
    {
        var response = Handler().Handle(Open(Path.Combine(_root, "src", "App.sln"), "Enterprise"));

        Assert.False(response.Ok);
        Assert.Empty(_open.Calls);
    }
}

public sealed class RequestHandlerTests : IDisposable
{
    private const string Script = "scripts/debug/reset.ps1";
    private const string Approved = "Write-Output 'reset v1'";

    private readonly string _base = Path.Combine(Path.GetTempPath(), "sh-broker-" + Guid.NewGuid());
    private readonly string _root;
    private readonly string _data;
    private readonly string _staging;
    private readonly FakeElevation _elevation = new(true);
    private readonly FakeVolumes _volumes = new();
    private readonly FakeInspector _inspector = new();
    private readonly FakeInterpreter _interpreter = new();
    private readonly FakeSigner _signer = new();
    private readonly FakeRunner _runner = new();
    private readonly List<string> _audit = new();
    private readonly ScriptHelperConfig _config;
    private readonly ProjectRegistry _registry;
    private readonly VersionCounter _versions;
    private string _projectId = string.Empty;
    private const string Owner = "S-1-5-21-1111111111-2222222222-3333333333-1001";

    public RequestHandlerTests()
    {
        _root = Path.Combine(_base, "repo");
        _data = Path.Combine(_base, "data");
        _staging = Path.Combine(_base, "staging");
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_staging);
        _config = new ScriptHelperConfig(_data);
        _registry = new ProjectRegistry(_config.RegistryPath, _elevation, _volumes, @"C:\Users\tester", currentUserSid: () => Owner);
        _versions = new VersionCounter(_config.VersionsDirectory);

        WriteFile(ManifestParser.FileName, """{ "scripts": [ { "path": "scripts/debug/*.ps1" } ] }""");
        WriteFile(Script, Approved);
        WriteFile("scripts/debug/other.ps1", "Write-Output 'other'");
        Directory.CreateDirectory(Path.Combine(ProgramDataBase, "AiDevHelpersStaging"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_base)) Directory.Delete(_base, recursive: true);
    }

    private void WriteFile(string rel, string text)
    {
        var path = Path.Combine(_root, rel.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private RequestHandler Handler(IVisibleScriptRunner? visible = null) => new(
        _registry, _signer, _versions, _config, _inspector, _interpreter, _runner, _staging, _audit.Add, visible,
        programDataBase: ProgramDataBase, folderSecurity: AdminOnlyFolder);

    private static System.Security.AccessControl.FileSystemSecurity AdminOnlyFolder(string path)
    {
        var security = new System.Security.AccessControl.DirectorySecurity();
        security.SetSecurityDescriptorSddlForm("O:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)");
        return security;
    }

    private static System.Security.AccessControl.FileSystemSecurity UserWritableFolder(string path)
    {
        var security = new System.Security.AccessControl.DirectorySecurity();
        security.SetSecurityDescriptorSddlForm("O:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;FW;;;" + Owner + ")");
        return security;
    }

    private BrokerRequest VisibleRequest(string script = Script, params string[] args) =>
        new(_root, script, args, Owner, BrokerRequest.InteractiveKind);

    /// <summary>Registers the project and approves the script, as the setup steps would.</summary>
    private void RegisterAndApprove(string script = Script)
    {
        var reg = _registry.Register(_root);
        Assert.True(reg.Ok, reg.Reason);
        _projectId = reg.ProjectId!;

        var fp = FingerprintBuilder.Build(_root, script, _interpreter, _inspector);
        var allowHash = Fingerprint.Sha256Hex(File.ReadAllBytes(ManifestParser.PathIn(_root)));
        var version = _versions.Get(_projectId) + 1;
        ApprovalStore.Save(
            _config.ApprovalsPath(_projectId),
            new ApprovalDocument(_projectId, _root, version, allowHash,
                new[] { new ApprovalRecord(script, fp.Fingerprint) }, Signature: ""),
            _signer);
        _versions.Bump(_projectId, version);
    }

    private BrokerRequest Request(string script = Script, params string[] args) =>
        new(_root, script, args, Owner);

    private void ApproveAllowAll(string settingsJson)
    {
        var reg = _registry.Register(_root);
        Assert.True(reg.Ok, reg.Reason);
        _projectId = reg.ProjectId!;
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        var settings = AiDevHelpers.Common.RepoSettingsFile.SettingsPath(_root);
        File.WriteAllText(settings, settingsJson);
        var version = _versions.Get(_projectId) + 1;
        AllowAllStore.Save(
            _config.AllowAllPath(_projectId),
            new AllowAllApproval(_projectId, _root, version, AiDevHelpers.Common.RepoSettingsFile.Hash(settings), ""),
            _signer);
        _versions.Bump(_projectId, version);
    }

    [Fact]
    public void AllowAll_RunsAScriptThatIsNotInTheManifestOrApproved()
    {
        ApproveAllowAll("""{"allowAll":true}""");
        WriteFile("tools/anything.ps1", "Write-Output 'free'");

        var r = Handler().Handle(Request("tools/anything.ps1"));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    [Fact]
    public void AllowAllRequestedWithoutAnApproval_UsesTheNormalChecks()
    {
        _registry.Register(_root);
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(AiDevHelpers.Common.RepoSettingsFile.SettingsPath(_root), """{"allowAll":true}""");
        WriteFile("tools/anything.ps1", "Write-Output 'free'");

        var r = Handler().Handle(Request("tools/anything.ps1"));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void EditingTheSettingsAfterAllowAllWasApproved_FallsBackToTheNormalChecks()
    {
        ApproveAllowAll("""{"allowAll":true}""");
        File.WriteAllText(AiDevHelpers.Common.RepoSettingsFile.SettingsPath(_root), """{"allowAll":true,"IdeTools":{}}""");
        WriteFile("tools/anything.ps1", "Write-Output 'free'");

        var r = Handler().Handle(Request("tools/anything.ps1"));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void AllowAllDoesNotLiftTheInsideTheRepoRule()
    {
        ApproveAllowAll("""{"allowAll":true}""");

        var r = Handler().Handle(Request("../outside.ps1"));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void AllowAllDoesNotLiftTheOwnerCheck()
    {
        ApproveAllowAll("""{"allowAll":true}""");
        WriteFile("tools/anything.ps1", "Write-Output 'free'");

        var r = Handler().Handle(new BrokerRequest(_root, "tools/anything.ps1", Array.Empty<string>(), "S-1-5-21-someone-else"));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    // Regression guards for the staging-root rule: today these pass (allow-all lifts the checks);
    // they must stay green once the rule lands, because the exact folder is what a real install sends.
    [Fact]
    public void AllowAll_ServiceInstallWithTheExactStagingFolder_StillRuns()
    {
        ApproveAllowAll("""{"allowAll":true}""");
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        var folder = Path.Combine(ProgramDataBase, "AiDevHelpersStaging");

        var r = Handler().Handle(Request("tools/service-install.ps1", "-SourceFolder", folder));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    [Fact]
    public void AllowAll_ServiceInstallWithTheStagingFolderAndATrailingBackslash_StillRuns()
    {
        ApproveAllowAll("""{"allowAll":true}""");
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        var folder = Path.Combine(ProgramDataBase, "AiDevHelpersStaging") + "\\";

        var r = Handler().Handle(Request("tools/service-install.ps1", "-SourceFolder", folder));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    // Regression guards on the manifest path: the manifest declares -SourceFolder with a '*' value.
    // Today the exact folder runs; a repeated flag or a positional value is refused by the count check.
    private void ManifestWithServiceInstallSourceFolderWildcard() => WriteFile(ManifestParser.FileName,
        """{ "scripts": [ { "path": "tools/service-install.ps1", "args": ["-SourceFolder", "*"] } ] }""");

    [Fact]
    public void Manifest_ServiceInstallWithTheExactStagingFolder_StillRuns()
    {
        ManifestWithServiceInstallSourceFolderWildcard();
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        RegisterAndApprove("tools/service-install.ps1");
        var folder = Path.Combine(ProgramDataBase, "AiDevHelpersStaging");

        var r = Handler().Handle(Request("tools/service-install.ps1", "-SourceFolder", folder));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    [Fact]
    public void Manifest_ServiceInstallWithTheStagingFolderAndATrailingBackslash_StillRuns()
    {
        ManifestWithServiceInstallSourceFolderWildcard();
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        RegisterAndApprove("tools/service-install.ps1");
        var folder = Path.Combine(ProgramDataBase, "AiDevHelpersStaging") + "\\";

        var r = Handler().Handle(Request("tools/service-install.ps1", "-SourceFolder", folder));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    [Fact]
    public void Manifest_ServiceInstallWithTheFlagRepeated_IsDeniedAndNothingRuns()
    {
        ManifestWithServiceInstallSourceFolderWildcard();
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        RegisterAndApprove("tools/service-install.ps1");
        var folder = Path.Combine(ProgramDataBase, "AiDevHelpersStaging");

        var r = Handler().Handle(Request("tools/service-install.ps1", "-SourceFolder", folder, "-SourceFolder", folder));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Manifest_ServiceInstallWithAPositionalFolder_IsDeniedAndNothingRuns()
    {
        ManifestWithServiceInstallSourceFolderWildcard();
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        RegisterAndApprove("tools/service-install.ps1");
        var folder = Path.Combine(ProgramDataBase, "AiDevHelpersStaging");

        var r = Handler().Handle(Request("tools/service-install.ps1", folder));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    // Red tests for the staging-root rule (unit 1). They fail today because allow-all, and the manifest
    // with a literal value, accept any argument. Each must pass once RequestHandler.Decide refuses it.
    private string ProgramDataBase => Path.Combine(_base, "programdata");

    private RequestHandler HandlerWithProgramData() => new(
        _registry, _signer, _versions, _config, _inspector, _interpreter, _runner, _staging, _audit.Add,
        programDataBase: ProgramDataBase, folderSecurity: AdminOnlyFolder);

    // Red: a manifest that names the staging token accepts the expanded staging folder, which is what the broker passes in.
    [Fact]
    public void Manifest_ServiceInstallWithTheTokenExpandedToTheStagingFolder_Runs()
    {
        WriteFile(ManifestParser.FileName,
            """{ "scripts": [ { "path": "tools/service-install.ps1", "args": ["-SourceFolder", "%ProgramData%\\AiDevHelpersStaging"] } ] }""");
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        RegisterAndApprove("tools/service-install.ps1");

        var r = HandlerWithProgramData().Handle(Request("tools/service-install.ps1", "-SourceFolder", Path.Combine(ProgramDataBase, "AiDevHelpersStaging")));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    // Red: an exact staging folder that a user can write is refused, even with a well-formed call and an allow-all.
    [Fact]
    public void A_staging_folder_a_user_can_write_is_refused()
    {
        ApproveAllowAll("""{"allowAll":true}""");
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        var handler = new RequestHandler(_registry, _signer, _versions, _config, _inspector, _interpreter, _runner, _staging, _audit.Add,
            programDataBase: ProgramDataBase, folderSecurity: UserWritableFolder);

        var r = handler.Handle(Request("tools/service-install.ps1", "-SourceFolder", Path.Combine(ProgramDataBase, "AiDevHelpersStaging")));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    public static IEnumerable<object[]> ForbiddenServiceInstallArgs() => new[]
    {
        new object[] { new[] { "-SourceFolder", @"\\server\share\AiDevHelpersStaging" } },
        new object[] { new[] { "-SourceFolder", @"C:\Program Files\AiDevHelpers" } },
        new object[] { new[] { "-SourceFolder", "{STAGING}2" } },
        new object[] { new[] { "-SourceFolder", @"{STAGING}\..\Evil" } },
        new object[] { new[] { "-SourceFolder", "{STAGING}", "-SourceFolder", "{STAGING}" } },
        new object[] { new[] { "-SourceFolder", "*" } },
        new object[] { new[] { "{STAGING}" } },
        new object[] { new[] { "-Source", "{STAGING}" } },
        new object[] { new[] { "-SourceFolder:{STAGING}" } },
        new object[] { new[] { "-SourceFolder", "%ProgramData%\\AiDevHelpersStaging" } },
        new object[] { new[] { "-sourcefolder", "{STAGING}" } },
    };

    [Theory]
    [MemberData(nameof(ForbiddenServiceInstallArgs))]
    public void AllowAll_ServiceInstallWithAForbiddenArgument_IsRefused(string[] args)
    {
        ApproveAllowAll("""{"allowAll":true}""");
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        var staging = Path.Combine(ProgramDataBase, "AiDevHelpersStaging");

        var r = HandlerWithProgramData().Handle(Request("tools/service-install.ps1", args.Select(a => a.Replace("{STAGING}", staging)).ToArray()));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Manifest_ServiceInstallWithTheLiteralTokenAsTheValue_IsRefused()
    {
        WriteFile(ManifestParser.FileName,
            """{ "scripts": [ { "path": "tools/service-install.ps1", "args": ["-SourceFolder", "%ProgramData%\\AiDevHelpersStaging"] } ] }""");
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        RegisterAndApprove("tools/service-install.ps1");

        var r = HandlerWithProgramData().Handle(Request("tools/service-install.ps1", "-SourceFolder", "%ProgramData%\\AiDevHelpersStaging"));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    private BrokerRequest VerifyRequest(string sid = Owner) => new(_root, string.Empty, Array.Empty<string>(), sid, BrokerRequest.VerifyKind);

    [Fact]
    public void Verify_ReportsEachListedScript_AndRunsNothing()
    {
        RegisterAndApprove();

        var r = Handler().Handle(VerifyRequest());

        Assert.True(r.Ok, r.Reason);
        Assert.Empty(_runner.Runs);
        using var json = System.Text.Json.JsonDocument.Parse(r.Stdout);
        var scripts = json.RootElement.GetProperty("scripts").EnumerateArray()
            .ToDictionary(s => s.GetProperty("path").GetString()!, s => s.GetProperty("status").GetString());
        Assert.Equal("Approved", scripts[Script]);
        Assert.Equal("Unsigned", scripts["scripts/debug/other.ps1"]);
        Assert.Equal(1, r.ExitCode);
    }

    [Fact]
    public void Verify_ExitsZeroWhenEverythingListedIsApproved()
    {
        RegisterAndApprove();
        File.Delete(Path.Combine(_root, "scripts", "debug", "other.ps1"));

        var r = Handler().Handle(VerifyRequest());

        Assert.True(r.Ok, r.Reason);
        Assert.Equal(0, r.ExitCode);
    }

    [Fact]
    public void Verify_FromANonOwner_IsDenied()
    {
        RegisterAndApprove();

        var r = Handler().Handle(VerifyRequest("S-1-5-21-someone-else"));

        Assert.False(r.Ok);
        Assert.Contains("not the project owner", r.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Verify_ForAnUnregisteredProject_IsDenied()
    {
        var r = Handler().Handle(VerifyRequest());

        Assert.False(r.Ok);
        Assert.Contains("not registered", r.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Request_from_a_sid_that_is_not_the_owner_is_denied_and_nothing_runs()
    {
        RegisterAndApprove();

        var r = Handler().Handle(new BrokerRequest(_root, Script, Array.Empty<string>(), "S-1-5-21-someone-else"));

        Assert.False(r.Ok);
        Assert.Contains("not the project owner", r.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Request_with_no_sid_is_denied_and_nothing_runs()
    {
        RegisterAndApprove();

        var r = Handler().Handle(new BrokerRequest(_root, Script, Array.Empty<string>()));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Owner_sid_comparison_ignores_case()
    {
        RegisterAndApprove();

        var r = Handler().Handle(new BrokerRequest(_root, Script, Array.Empty<string>(), Owner.ToLowerInvariant()));

        Assert.True(r.Ok, r.Reason);
    }

    [Fact]
    public void Unregistered_project_is_denied_and_nothing_runs()
    {
        var r = Handler().Handle(Request());

        Assert.False(r.Ok);
        Assert.Contains("not registered", r.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_runner.Runs);
        Assert.Single(_audit);
    }

    [Fact]
    public void Unlisted_script_is_denied_and_nothing_runs()
    {
        RegisterAndApprove();
        WriteFile("scripts/other/evil.ps1", "Write-Output 'evil'");

        var r = Handler().Handle(Request("scripts/other/evil.ps1"));

        Assert.False(r.Ok);
        Assert.Contains("not in the allowlist", r.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Arguments_outside_the_allowed_pattern_are_denied()
    {
        RegisterAndApprove();

        var r = Handler().Handle(Request(Script, "-Force"));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Approved_unchanged_script_runs_from_a_staged_copy_and_returns_its_output()
    {
        RegisterAndApprove();

        var r = Handler().Handle(Request());

        Assert.True(r.Ok, r.Reason);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal("out", r.Stdout);
        var run = Assert.Single(_runner.Runs);
        Assert.False(run.Path.StartsWith(_root, StringComparison.OrdinalIgnoreCase), "must not run from the repo");
        Assert.StartsWith(_staging, run.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Approved, run.ContentAtRun.TrimEnd());
    }

    [Fact]
    public void The_staged_copy_is_removed_after_the_run()
    {
        RegisterAndApprove();

        Handler().Handle(Request());

        Assert.Empty(Directory.GetFileSystemEntries(_staging));
    }

    [Fact]
    public void Script_edited_after_approval_is_denied_and_nothing_runs()
    {
        RegisterAndApprove();
        WriteFile(Script, "Write-Output 'tampered'");

        var r = Handler().Handle(Request());

        Assert.False(r.Ok);
        Assert.Contains("re-approval needed", r.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_runner.Runs);
        Assert.Empty(Directory.GetFileSystemEntries(_staging));
    }

    [Fact]
    public void Dependency_edited_after_approval_is_denied_and_nothing_runs()
    {
        WriteFile(Script, ". .\\helpers.ps1");
        WriteFile("scripts/debug/helpers.ps1", "helper v1");
        RegisterAndApprove();
        WriteFile("scripts/debug/helpers.ps1", "helper v2");

        var r = Handler().Handle(Request());

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Every_decision_is_audited_allowed_and_denied()
    {
        RegisterAndApprove();

        Handler().Handle(Request());
        Handler().Handle(Request("scripts/debug/nope.ps1"));

        Assert.Equal(2, _audit.Count);
        Assert.Contains("allowed", _audit[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("denied", _audit[1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dot_dot_escape_is_denied_and_nothing_runs()
    {
        RegisterAndApprove();

        var r = Handler().Handle(Request("../outside.ps1"));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Interactive_RunsTheApprovedStagedScriptInTheVisibleRunner_NotTheCapturedOne()
    {
        RegisterAndApprove();
        var visible = new FakeVisible();

        var r = Handler(visible).Handle(VisibleRequest(Script));

        Assert.True(r.Ok, r.Reason);
        Assert.Equal("transcript", r.Stdout);
        var run = Assert.Single(visible.Runs);
        Assert.Equal(Approved, run.ContentAtRun);
        Assert.Empty(run.Args);
        Assert.Empty(_runner.Runs);
        Assert.Contains("visible", _audit.Last(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Interactive_AnUnapprovedOrUnlistedScript_IsDenied_AndNothingOpens()
    {
        RegisterAndApprove();
        var visible = new FakeVisible();

        var unlisted = Handler(visible).Handle(VisibleRequest("scripts/other/x.ps1"));
        var unapproved = Handler(visible).Handle(VisibleRequest("scripts/debug/other.ps1"));

        Assert.False(unlisted.Ok);
        Assert.False(unapproved.Ok);
        Assert.Empty(visible.Runs);
    }

    [Fact]
    public void Interactive_ARequesterThatIsNotTheOwner_IsDenied()
    {
        RegisterAndApprove();
        var visible = new FakeVisible();

        var r = Handler(visible).Handle(new BrokerRequest(_root, Script, [], "S-1-5-21-9-9-9-9", BrokerRequest.InteractiveKind));

        Assert.False(r.Ok);
        Assert.Empty(visible.Runs);
    }

    [Fact]
    public void Interactive_ABrokerWithoutAVisibleRunner_Refuses()
    {
        RegisterAndApprove();

        var r = Handler().Handle(VisibleRequest());

        Assert.False(r.Ok);
        Assert.Contains("not available", r.Reason);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void Interactive_ScriptChangedAfterApproval_IsDenied()
    {
        RegisterAndApprove();
        WriteFile(Script, "Write-Output 'tampered'");
        var visible = new FakeVisible();

        var r = Handler(visible).Handle(VisibleRequest());

        Assert.False(r.Ok);
        Assert.Empty(visible.Runs);
    }
    private const string Mine = "scripts/user/mine.ps1";

    // Registers the project and records a user allow for a script that the repo manifest does not list.
    private void AllowForUser(string script = Mine, string[]? args = null, string? content = null, long? version = null)
    {
        WriteFile(script, content ?? "Write-Output 'mine'");
        if (_registry.Find(_root) is null)
        {
            var reg = _registry.Register(_root);
            Assert.True(reg.Ok, reg.Reason);
            _projectId = reg.ProjectId!;
        }
        else
        {
            _projectId = _registry.Find(_root)!.Id;
        }

        var fp = FingerprintBuilder.Build(_root, script, _interpreter, _inspector);
        var v = version ?? _versions.Get(UserAllowStore.VersionKey(_projectId)) + 1;
        var doc = new UserAllowDocument(_projectId, _root, v, [new UserAllowEntry(script, args ?? [], fp.Fingerprint)], "");
        UserAllowStore.Save(_config.UserAllowPath(_projectId), doc, _signer);
        _versions.Bump(UserAllowStore.VersionKey(_projectId), v);
    }

    [Fact]
    public void UserAllow_RunsAScriptTheRepoManifestDoesNotList()
    {
        AllowForUser();

        var r = Handler().Handle(Request(Mine));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    [Fact]
    public void UserAllow_WorksWithoutAnyElevatedJsonInTheRepo()
    {
        File.Delete(ManifestParser.PathIn(_root));
        AllowForUser();

        Assert.True(Handler().Handle(Request(Mine)).Ok);
    }

    [Fact]
    public void UserAllow_AScriptChangedAfterTheAllow_IsDenied()
    {
        AllowForUser();
        WriteFile(Mine, "Write-Output 'tampered'");

        var r = Handler().Handle(Request(Mine));

        Assert.False(r.Ok);
        Assert.Contains("changed since", r.Reason);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void UserAllow_OtherArgumentsOrOtherScripts_AreDenied()
    {
        AllowForUser(args: ["-Fast"]);
        WriteFile("scripts/user/other.ps1", "Write-Output 'other'");

        Assert.False(Handler().Handle(Request(Mine)).Ok);
        Assert.False(Handler().Handle(Request(Mine, "-Slow")).Ok);
        Assert.False(Handler().Handle(Request("scripts/user/other.ps1", "-Fast")).Ok);
        Assert.True(Handler().Handle(Request(Mine, "-Fast")).Ok);
    }

    [Fact]
    public void UserAllow_AReplayedOrCopiedFile_IsDenied()
    {
        AllowForUser(version: 1);
        _versions.Bump(UserAllowStore.VersionKey(_projectId), 5);
        Assert.False(Handler().Handle(Request(Mine)).Ok);

        var path = _config.UserAllowPath(_projectId);
        var doc = UserAllowStore.Load(path, _signer).Document;
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(doc! with { ProjectRoot = @"C:\somewhere\else" }));
        _versions.Bump(UserAllowStore.VersionKey(_projectId), 5);

        Assert.False(Handler().Handle(Request(Mine)).Ok);
    }

    [Fact]
    public void UserAllow_AFileWithABadSignature_IsIgnored()
    {
        AllowForUser();
        var path = _config.UserAllowPath(_projectId);
        File.WriteAllText(path, File.ReadAllText(path).Replace("Write", "Write").Replace("\"Signature\": \"", "\"Signature\": \"x"));

        var r = Handler().Handle(Request(Mine));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    [Fact]
    public void UserAllow_NeverWidensTheManifest_AManifestScriptStillNeedsItsApproval()
    {
        AllowForUser();

        var r = Handler().Handle(Request(Script));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    // Red: a folder allow lifts only the normal checks, not the staging-root rule, so each forbidden argument must be refused.
    [Theory]
    [MemberData(nameof(ForbiddenServiceInstallArgs))]
    public void FolderAllow_ServiceInstallWithAForbiddenArgument_IsRefused(string[] args)
    {
        _registry.Register(_root);
        FolderAllowStore.Save(_config.FolderAllowDirectory, Path.Combine(_root, "**", "**"), _signer, _versions);
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");
        var staging = Path.Combine(ProgramDataBase, "AiDevHelpersStaging");

        var r = HandlerWithProgramData().Handle(Request("tools/service-install.ps1", args.Select(a => a.Replace("{STAGING}", staging)).ToArray()));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    // Guard: the exact staging folder runs under a folder allow. Passes today; it shows the folder-allow setup works.
    [Fact]
    public void FolderAllow_ServiceInstallWithTheExactStagingFolder_StillRuns()
    {
        _registry.Register(_root);
        FolderAllowStore.Save(_config.FolderAllowDirectory, Path.Combine(_root, "**", "**"), _signer, _versions);
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");

        var r = HandlerWithProgramData().Handle(Request("tools/service-install.ps1", "-SourceFolder", Path.Combine(ProgramDataBase, "AiDevHelpersStaging")));

        Assert.True(r.Ok, r.Reason);
        Assert.Single(_runner.Runs);
    }

    // Red: a user allow matches exact arguments, so it must not let a forbidden argument through either.
    [Theory]
    [MemberData(nameof(ForbiddenServiceInstallArgs))]
    public void UserAllow_ServiceInstallWithAForbiddenArgument_IsRefused(string[] args)
    {
        var staging = Path.Combine(ProgramDataBase, "AiDevHelpersStaging");
        var resolved = args.Select(a => a.Replace("{STAGING}", staging)).ToArray();
        AllowForUser("tools/service-install.ps1", resolved);

        var r = HandlerWithProgramData().Handle(Request("tools/service-install.ps1", resolved));

        Assert.False(r.Ok);
        Assert.Empty(_runner.Runs);
    }

    // Red: the reason the broker returns for a refused install must classify as Stop, not as an allow prompt.
    [Fact]
    public void A_refused_install_source_stops_the_run_flow_instead_of_offering_an_allow()
    {
        ApproveAllowAll("""{"allowAll":true}""");
        WriteFile("tools/service-install.ps1", "Write-Output 'install'");

        var r = Handler().Handle(Request("tools/service-install.ps1", "-SourceFolder", "C:\\somewhere"));

        Assert.False(r.Ok);
        Assert.Equal(RunStep.Stop, RunPlanner.Next(new ClientResult(false, r.Reason, null, string.Empty, string.Empty), false, new HashSet<RunStep>()));
    }
}

// Red tests for the staging-folder trust rule (unit 1). The rule is a pure function over the folder's security descriptor.
public sealed class StagingFolderTrustTests
{
    private const string UserSid = "S-1-5-21-1111111111-2222222222-3333333333-1001";
    private const string AdminOnly = "O:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)";

    public static IEnumerable<object[]> UntrustedDirectories() => new[]
    {
        new object[] { "O:" + UserSid + "D:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)" },
        new object[] { AdminOnly + "(A;OICI;FW;;;" + UserSid + ")" },
        new object[] { AdminOnly + "(A;OICI;FW;;;BU)" },
        new object[] { AdminOnly + "(A;OICI;WO;;;" + UserSid + ")" },
        new object[] { AdminOnly + "(A;OICI;SD;;;" + UserSid + ")" },
        new object[] { AdminOnly + "(A;OICI;WD;;;" + UserSid + ")" },
        new object[] { AdminOnly + "(A;;GA;;;CO)" },
        new object[] { AdminOnly + "(A;OICIIO;FW;;;" + UserSid + ")" },
    };

    [Theory]
    [MemberData(nameof(UntrustedDirectories))]
    public void A_folder_a_non_administrator_can_change_is_refused(string sddl)
    {
        Assert.NotNull(StagingFolderTrust.Refusal(DirSecurity(sddl)));
    }

    // Guard: an admin-owned folder with admin-only access is trusted. Passes today because the stub accepts everything.
    [Fact]
    public void An_admin_only_folder_is_trusted()
    {
        Assert.Null(StagingFolderTrust.Refusal(DirSecurity(AdminOnly)));
    }

    // Guard: CREATOR OWNER access that applies only to children is ignored for the folder itself.
    [Fact]
    public void Inherit_only_creator_owner_access_is_ignored()
    {
        Assert.Null(StagingFolderTrust.Refusal(DirSecurity(AdminOnly + "(A;OICIIO;GA;;;CO)")));
    }

    [Fact]
    public void A_file_entry_a_non_administrator_can_write_is_refused()
    {
        var file = new System.Security.AccessControl.FileSecurity();
        file.SetSecurityDescriptorSddlForm("O:BAD:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FW;;;" + UserSid + ")");

        Assert.NotNull(StagingFolderTrust.Refusal(file));
    }

    private static System.Security.AccessControl.DirectorySecurity DirSecurity(string sddl)
    {
        var security = new System.Security.AccessControl.DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(sddl);
        return security;
    }
}

// Red tests for the staging-folder walker: the folder and every entry under it, checked before descending.
public sealed class StagingFolderWalkTests : IDisposable
{
    private const string AdminOnly = "O:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)";

    private readonly string _base = Path.Combine(Path.GetTempPath(), "sh-walk-" + Guid.NewGuid());
    private readonly string _folder;
    private readonly FakeInspector _inspector = new();

    public StagingFolderWalkTests()
    {
        _folder = Path.Combine(_base, "AiDevHelpersStaging");
        Directory.CreateDirectory(Path.Combine(_folder, "sub"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_base)) Directory.Delete(_base, recursive: true);
    }

    private static System.Security.AccessControl.FileSystemSecurity AdminOnlySecurity(string path)
    {
        var security = new System.Security.AccessControl.DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(AdminOnly);
        return security;
    }

    [Fact]
    public void A_missing_folder_is_refused_without_throwing()
    {
        var missing = Path.Combine(_base, "missing");

        Assert.NotNull(StagingFolderTrust.Walk(missing, _inspector, AdminOnlySecurity));
    }

    [Fact]
    public void A_reparse_point_at_the_root_is_refused()
    {
        _inspector.ReparsePaths.Add(_folder);

        Assert.NotNull(StagingFolderTrust.Walk(_folder, _inspector, AdminOnlySecurity));
    }

    [Fact]
    public void A_reparse_point_inside_the_folder_is_refused()
    {
        _inspector.ReparsePaths.Add(Path.Combine(_folder, "sub"));

        Assert.NotNull(StagingFolderTrust.Walk(_folder, _inspector, AdminOnlySecurity));
    }

    [Fact]
    public void An_entry_that_cannot_be_read_is_refused_without_throwing()
    {
        var sub = Path.Combine(_folder, "sub");
        System.Security.AccessControl.FileSystemSecurity Unreadable(string path)
        {
            if (string.Equals(path, sub, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("denied");
            return AdminOnlySecurity(path);
        }

        Assert.NotNull(StagingFolderTrust.Walk(_folder, _inspector, Unreadable));
    }

    // Guard: an admin-only tree with no reparse points is trusted. Passes today because the stub accepts everything.
    [Fact]
    public void An_admin_only_tree_is_trusted()
    {
        Assert.Null(StagingFolderTrust.Walk(_folder, _inspector, AdminOnlySecurity));
    }
}
