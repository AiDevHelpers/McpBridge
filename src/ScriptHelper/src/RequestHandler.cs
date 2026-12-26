using System.Security.AccessControl;
using System.Security.Principal;
using AiDevHelpers.Common.Contracts;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// One request to the broker. Kind "run" runs a script; Kind "verify" only reports the approval status of the project's allowlisted
/// files and runs nothing.
/// </summary>
public sealed record BrokerRequest(string ProjectRoot, string Script, IReadOnlyList<string> Args, string RequesterSid = "", string Kind = BrokerRequest.RunKind)
{
    public const string RunKind = "run";
    public const string VerifyKind = "verify";

    /// <summary>Runs the script in a visible console window. The same checks as a run apply first.</summary>
    public const string InteractiveKind = "interactive";

    /// <summary>Opens a solution in an edition: Args are the solution path and the edition (Normal or Insiders).</summary>
    public const string OpenKind = "open";

    /// <summary>Runs a program with a secret: Script is the secret's name; Args are the program path, the host, the delivery and then its arguments.</summary>
    public const string SecretKind = "secret";
}

/// <summary>Starts a Visual Studio solution in an edition, through the installed AiDevHelpers.OpenSolution.exe. Only the broker calls it.</summary>
public interface IOpenSolutionRunner
{
    ScriptRunResult Open(string solutionPath, string edition);
}

/// <summary>
/// Runs the installed AiDevHelpers.OpenSolution.exe with the solution and the edition as separate arguments (no shell).
/// The command is the one installed beside the broker; the install step checks its SHA-256 pin.
/// </summary>
public sealed class OpenSolutionProcessRunner(string commandPath, TimeSpan timeout) : IOpenSolutionRunner
{
    public ScriptRunResult Open(string solutionPath, string edition)
    {
        if (!File.Exists(commandPath))
        {
            return new ScriptRunResult(-1, string.Empty, "AiDevHelpers.OpenSolution is not installed beside the broker.", false);
        }

        // The shared runner passes each argument without a shell and stops the process tree on timeout.
        var result = AiDevHelpers.Common.Processes.CommandRunner
            .RunAsync(new AiDevHelpers.Common.Processes.CommandRequest
            {
                FileName = commandPath,
                Arguments = [solutionPath, edition],
                Timeout = timeout,
            })
            .GetAwaiter().GetResult();

        if (!result.Launched)
        {
            return new ScriptRunResult(-1, string.Empty, "AiDevHelpers.OpenSolution did not start.", false);
        }

        return new ScriptRunResult(result.TimedOut ? -1 : result.ExitCode, result.StdOut, result.StdErr, result.TimedOut);
    }
}

public sealed record BrokerResponse(bool Ok, string Reason, int? ExitCode, string Stdout, string Stderr);

/// <summary>
/// Decides and runs one request. The script that runs is a staged copy of the approved file set,
/// and the approval is checked against that copy, so what runs is exactly what was approved.
/// Every decision is audited.
/// </summary>
public sealed class RequestHandler
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(5);

    // Shorter than the 10 minutes scripthelper waits for an answer, so the broker always answers first.
    private static readonly TimeSpan VisibleTimeout = TimeSpan.FromMinutes(9);

    private readonly ProjectRegistry _registry;
    private readonly IApprovalSigner _signer;
    private readonly VersionCounter _versions;
    private readonly ScriptHelperConfig _config;
    private readonly IPathInspector _inspector;
    private readonly IInterpreterInfo _interpreter;
    private readonly IScriptRunner _runner;
    private readonly string _stagingRoot;
    private readonly Action<string> _audit;
    private readonly IVisibleScriptRunner? _visible;
    private readonly IOpenSolutionRunner? _openRunner;
    private readonly Func<string, SecretUseService>? _secrets;
    private readonly string _programDataBase;
    private readonly Func<string, System.Security.AccessControl.FileSystemSecurity>? _folderSecurity;

    public RequestHandler(
        ProjectRegistry registry,
        IApprovalSigner signer,
        VersionCounter versions,
        ScriptHelperConfig config,
        IPathInspector inspector,
        IInterpreterInfo interpreter,
        IScriptRunner runner,
        string stagingRoot,
        Action<string> audit,
        IVisibleScriptRunner? visible = null,
        IOpenSolutionRunner? openRunner = null,
        Func<string, SecretUseService>? secrets = null,
        string? programDataBase = null,
        Func<string, System.Security.AccessControl.FileSystemSecurity>? folderSecurity = null)
    {
        _programDataBase = programDataBase ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        _folderSecurity = folderSecurity;
        _secrets = secrets;
        _visible = visible;
        _openRunner = openRunner;
        _registry = registry;
        _signer = signer;
        _versions = versions;
        _config = config;
        _inspector = inspector;
        _interpreter = interpreter;
        _runner = runner;
        _stagingRoot = stagingRoot;
        _audit = audit;
    }

    public BrokerResponse Handle(BrokerRequest request)
    {
        if (request.Kind == BrokerRequest.VerifyKind)
            return Verify(request);

        if (request.Kind == BrokerRequest.OpenKind)
            return Open(request);

        if (request.Kind == BrokerRequest.SecretKind)
            return UseSecret(request);

        if (request.Kind != BrokerRequest.RunKind && request.Kind != BrokerRequest.InteractiveKind)
            return Deny(request, "unknown request kind");

        var visible = request.Kind == BrokerRequest.InteractiveKind;
        if (visible && _visible is null)
            return Deny(request, "visible runs are not available in this broker");

        var response = Decide(request, visible, out var stageDir);
        if (stageDir is not null && Directory.Exists(stageDir))
        {
            Directory.Delete(stageDir, recursive: true);
        }

        return response;
    }

    // Opens a solution of a registered repo, owned by the requester, in Normal or Insiders. No repo approval is needed: the runner is the product's.
    private BrokerResponse Open(BrokerRequest request)
    {
        var project = _registry.Find(request.ProjectRoot);
        if (project is null)
            return Deny(request, "project is not registered");

        if (string.IsNullOrWhiteSpace(request.RequesterSid)
            || !string.Equals(project.OwnerSid, request.RequesterSid, StringComparison.OrdinalIgnoreCase))
        {
            return Deny(request, "requester is not the project owner");
        }

        if (request.Args.Count != 2)
            return Deny(request, "open takes a solution path and an edition");

        var solution = Path.GetFullPath(request.Args[0]);
        var root = Path.GetFullPath(project.Root).TrimEnd('\\') + "\\";
        if (!solution.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return Deny(request, "solution is outside the registered project");

        if (!File.Exists(solution))
            return Deny(request, "solution file does not exist");

        var edition = request.Args[1];
        if (!string.Equals(edition, "Normal", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(edition, "Insiders", StringComparison.OrdinalIgnoreCase))
        {
            return Deny(request, "edition must be Normal or Insiders");
        }

        if (_openRunner is null)
            return Deny(request, "opening solutions is not available in this broker");

        var result = _openRunner.Open(solution, edition);
        _audit($"open {solution} {edition} exit={result.ExitCode}");
        return new BrokerResponse(result.ExitCode == 0, result.ExitCode == 0 ? "opened" : "open failed", result.ExitCode, result.Stdout, result.Stderr);
    }

    private BrokerResponse UseSecret(BrokerRequest request)
    {
        var project = _registry.FindOrAdopt(request.ProjectRoot, request.RequesterSid);
        if (project is null)
            return Deny(request, "project is not registered");

        if (string.IsNullOrWhiteSpace(request.RequesterSid)
            || !string.Equals(project.OwnerSid, request.RequesterSid, StringComparison.OrdinalIgnoreCase))
        {
            return Deny(request, "requester is not the project owner");
        }

        return _secrets is null ? Deny(request, "secret use is not available in this broker") : _secrets(request.RequesterSid).Handle(project, request.Script, request.Args);
    }

    // Read-only: reports the approval status of every allowlisted file and runs nothing. Exit code 0 means all are approved.
    private BrokerResponse Verify(BrokerRequest request)
    {
        var project = _registry.FindOrAdopt(request.ProjectRoot, request.RequesterSid);
        if (project is null)
            return Deny(request, "project is not registered");

        if (string.IsNullOrWhiteSpace(request.RequesterSid)
            || !string.Equals(project.OwnerSid, request.RequesterSid, StringComparison.OrdinalIgnoreCase))
        {
            return Deny(request, "requester is not the project owner");
        }

        var report = AllowlistVerifier.Run(_config, _signer, _versions, _interpreter, _inspector, project);
        if (!report.Ok)
            return Deny(request, report.Reason);

        var body = System.Text.Json.JsonSerializer.Serialize(new
        {
            allowAllActive = report.AllowAllActive,
            fullyApproved = report.FullyApproved,
            scripts = report.Scripts.Select(s => new { path = s.Path, status = s.Status.ToString(), reason = s.Reason }),
        });
        _audit($"verified {project.Id} fullyApproved={report.FullyApproved}");
        return new BrokerResponse(true, "verified", report.FullyApproved ? 0 : 1, body, string.Empty);
    }

    private BrokerResponse Decide(BrokerRequest request, bool visible, out string? stageDir)
    {
        stageDir = null;

        var project = _registry.FindOrAdopt(request.ProjectRoot, request.RequesterSid);
        if (project is null)
            return Deny(request, "project is not registered");

        // Only the user the project was registered to may run its scripts. An empty requester
        // or a project with no recorded owner is refused.
        if (string.IsNullOrWhiteSpace(request.RequesterSid)
            || !string.Equals(project.OwnerSid, request.RequesterSid, StringComparison.OrdinalIgnoreCase))
        {
            return Deny(request, "requester is not the project owner");
        }

        var resolved = PathRules.ResolveInsideRoot(project.Root, request.Script);
        if (!resolved.Ok)
            return Deny(request, $"'{request.Script}': {resolved.Reason}");

        var rel = Path.GetRelativePath(project.Root, resolved.FullPath).Replace('\\', '/');
        var key = ApprovalStore.NormalizeScriptPath(rel);
        if (key is null)
            return Deny(request, $"'{request.Script}' is not a valid relative path");

        // The install scripts that take a source folder may receive only the admin-only staging folder. This runs before
        // allow-all, folder allow and the manifest, so none of them can lift it.
        var sourceRefusal = InstallSourceRefusal(rel, request.Args, _programDataBase);
        if (sourceRefusal is null && InstallSourceFlag(rel) is not null)
        {
            // The folder must also be trusted: owned by an administrator, and no one else able to change it.
            var security = _folderSecurity ?? new Func<string, FileSystemSecurity>(FolderSecurityOf);
            sourceRefusal = StagingFolderTrust.Walk(Path.Combine(_programDataBase, "AiDevHelpersStaging"), _inspector, security);
        }

        if (sourceRefusal is not null)
            return Deny(request, sourceRefusal);

        // Allow-all (requested by the repo's settings file, approved by this machine's admin store) replaces the manifest
        // allowlist and the per-script approval. The owner and inside-the-repo checks above still apply.
        var allowAll = AllowAllStore.IsActive(_config, _signer, project.Id, project.Root, _versions.Get(project.Id));

        // A folder grant (allow-folder) covers any script whose full path matches its glob, and skips the same checks as allow-all.
        var folderAllowed = !allowAll && FolderAllowStore.Allows(
            _config.FolderAllowDirectory, _signer, _versions, Path.GetFullPath(resolved.FullPath));
        var skipApproval = allowAll || folderAllowed;

        byte[] manifestBytes = [];
        UserAllowDocument? userAllows = null;
        var allowedByManifest = false;
        if (!skipApproval)
        {
            // What the team allows (the repo manifest), then what this user allowed on this machine. Either one is enough to get as far
            // as the fingerprint check; neither is needed when allow-all is active.
            var manifestDenial = ReadManifest(project.Root, rel, request.Args, _programDataBase, out manifestBytes, out allowedByManifest);
            if (!allowedByManifest)
            {
                userAllows = UserAllowStore.Usable(_config.UserAllowPath(project.Id), _signer, project.Id, project.Root, _versions.Get(UserAllowStore.VersionKey(project.Id)), out _);
                if (!UserAllowStore.HasEntry(userAllows, rel, request.Args))
                    return Deny(request, manifestDenial ?? "script is not allowed by the repo or by this user");
            }
        }

        // Stage the whole approved file set, then check the approval against the staged bytes.
        var pins = Allowlist.PinsFor(project.Root, rel);
        var source = FingerprintBuilder.Build(project.Root, rel, _interpreter, _inspector, pins);
        if (!source.Ok)
            return Deny(request, source.Reason);

        var stage = Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N"));
        stageDir = stage;
        Directory.CreateDirectory(stage);
        foreach (var file in source.Files)
        {
            var target = Path.Combine(stage, file.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(project.Root, file.Replace('/', '\\')), target, overwrite: false);
        }

        var staged = FingerprintBuilder.Build(stage, rel, _interpreter, _inspector, pins);
        if (!staged.Ok)
            return Deny(request, staged.Reason);

        if (!skipApproval && !allowedByManifest)
        {
            var userDecision = UserAllowStore.Authorize(userAllows, rel, request.Args, staged.Fingerprint);
            if (!userDecision.Allowed)
                return Deny(request, userDecision.Reason);
        }
        else if (!skipApproval)
        {
            var allowHash = Fingerprint.Sha256Hex(manifestBytes);
            var decision = ApprovalStore.Authorize(
                _config.ApprovalsPath(project.Id),
                _signer,
                project.Id,
                project.Root,
                _versions.Get(project.Id),
                rel,
                staged.Fingerprint,
                allowHash);
            if (!decision.Allowed)
                return Deny(request, decision.Reason);
        }

        var stagedScript = Path.Combine(stage, rel.Replace('/', '\\'));
        var run = visible
            ? _visible!.RunVisible(stagedScript, request.Args, VisibleTimeout)
            : _runner.Run(stagedScript, request.Args, RunTimeout);
        _audit($"allowed {project.Id} {rel} exit={run.ExitCode}{(visible ? " visible" : "")}{(allowAll ? " allow-all" : "")}{(folderAllowed ? " folder-allow" : "")}");
        return new BrokerResponse(true, "ran", run.ExitCode, run.Stdout, run.Stderr);
    }

    // The source-folder flag of an install script, matched by file name; null when the script takes no source folder.
    private static string? InstallSourceFlag(string rel)
    {
        var name = Path.GetFileName(rel);
        if (string.Equals(name, "service-install.ps1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "service-reinstall.ps1", StringComparison.OrdinalIgnoreCase))
        {
            return "-SourceFolder";
        }

        return string.Equals(name, "bootstrap-debug-install.ps1", StringComparison.OrdinalIgnoreCase) ? "-PackageDir" : null;
    }

    private static FileSystemSecurity FolderSecurityOf(string path)
    {
        if (Directory.Exists(path))
            return new DirectoryInfo(path).GetAccessControl();
        return new FileInfo(path).GetAccessControl();
    }

    // The install scripts that take a source folder (service-install and service-reinstall: -SourceFolder;
    // bootstrap-debug-install: -PackageDir) accept exactly two arguments: the flag, then the admin-only staging folder.
    // Matched by file name. Returns the refusal, or null when the script is not one of these or its arguments are well formed.
    private static string? InstallSourceRefusal(string rel, IReadOnlyList<string> args, string programDataBase)
    {
        var flag = InstallSourceFlag(rel);
        if (flag is null)
            return null;
        var name = Path.GetFileName(rel);

        var root = Path.Combine(programDataBase, "AiDevHelpersStaging").TrimEnd('\\');
        var wellFormed = args.Count == 2
            && string.Equals(args[0], flag, StringComparison.Ordinal)
            && string.Equals(args[1].TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase);
        return wellFormed ? null : $"{name} takes only {flag} set to the admin-only staging folder";
    }

    // Reads the repo manifest and says whether it allows the script. Returns the reason it does not, or null when it does. A missing or
    // unreadable manifest is a denial here, not an error, because a user allow can still cover the script.
    private static string? ReadManifest(string root, string rel, IReadOnlyList<string> args, string programDataBase, out byte[] bytes, out bool allowed)
    {
        bytes = [];
        allowed = false;
        try
        {
            bytes = File.ReadAllBytes(ManifestParser.PathIn(root));
        }
        catch (IOException)
        {
            return ".aidevhelpers/elevated.json cannot be read";
        }

        var manifest = ManifestParser.Parse(System.Text.Encoding.UTF8.GetString(bytes));
        if (!manifest.Ok)
            return manifest.Reason;

        var decision = Allowlist.Evaluate(manifest.Entries, rel, args, programDataBase);
        allowed = decision.Allowed;
        return decision.Allowed ? null : decision.Reason;
    }

    private BrokerResponse Deny(BrokerRequest request, string reason)
    {
        _audit($"denied {request.ProjectRoot} {request.Script}: {reason}");
        return new BrokerResponse(false, reason, null, string.Empty, string.Empty);
    }
}

/// <summary>
/// Decides whether a staging folder (or one of its entries) can be trusted as the source of an elevated install: owned by an
/// administrator, and writable, deletable, re-permissioned or re-owned by no one else. Returns the refusal, or null when trusted.
/// </summary>
public static class StagingFolderTrust
{
    private const string AdministratorsSid = "S-1-5-32-544";
    private const string SystemSid = "S-1-5-18";
    private const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
    private const string CreatorOwnerSid = "S-1-3-0";

    // Write, delete, change-permission and take-ownership rights, plus the generic write and all bits that include them.
    private const int WriteMask = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
        | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership);
    private const int GenericWrite = 0x40000000;
    private const int GenericAll = 0x10000000;

    /// <summary>Returns the refusal for one folder or file, or null when it is owned by an administrator and no one else can change it.</summary>
    public static string? Refusal(FileSystemSecurity security)
    {
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner is null || !IsTrusted(owner.Value))
            return "the staging folder is not owned by an administrator";

        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow)
                continue;
            if (rule.IdentityReference is not SecurityIdentifier who)
                return "the staging folder's access rules cannot be read";
            if (IsTrusted(who.Value))
                continue;
            // CREATOR OWNER access that applies only to children does not touch the folder itself.
            if (who.Value == CreatorOwnerSid && rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
                continue;
            var bits = (int)rule.FileSystemRights;
            if ((bits & WriteMask) != 0 || (bits & (GenericWrite | GenericAll)) != 0)
                return "the staging folder can be changed by someone other than an administrator";
        }

        return null;
    }

    /// <summary>Checks the folder and every entry under it before descending. A missing or unreadable entry is a refusal, not an exception.</summary>
    public static string? Walk(string folder, IPathInspector inspector, Func<string, FileSystemSecurity> securityOf)
    {
        if (!Directory.Exists(folder))
            return "the staging folder is missing";

        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            var path = pending.Pop();
            if (inspector.IsReparsePoint(path))
                return "the staging folder contains a reparse point";

            FileSystemSecurity security;
            try
            {
                security = securityOf(path);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                return "the staging folder cannot be read";
            }

            var refusal = Refusal(security);
            if (refusal is not null)
                return refusal;

            if (!Directory.Exists(path))
                continue;
            try
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(path))
                    pending.Push(child);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                return "the staging folder cannot be read";
            }
        }

        return null;
    }

    private static bool IsTrusted(string sid) => sid is AdministratorsSid or SystemSid or TrustedInstallerSid;
}
