using AiDevHelpers.Common;
using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Common.Processes;
using AiDevHelpers.Helpers.GateHelper;
using AiDevHelpers.Helpers.PackageHelper;
using ModelContextProtocol.Server;
using PackageApplyResult = AiDevHelpers.Helpers.GateHelper.PackageApplyResult;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Package setup checks and the full gate (D3, D6). gate_run executes the repo's build and test commands.</summary>
[ToolCategory("build-test")]
[McpServerToolType]
internal sealed class GateTools
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Check NuGet, pip and npm package setup in a folder: nuget.config, Directory.Packages.props, xunit analyzers, " +
                 "pinned requirements, and npm lockfiles. When it finds issues, it also lists the outdated packages for NuGet, npm and pip. " +
                 "Nothing is installed or edited.")]
    public static async Task<string> PackageCheck(
        [Description("Folder to check, usually the repo root")] string root,
        CancellationToken ct = default)
    {
        try
        {
            var findings = PackageChecks.Analyze(root);
            // Always run the outdated and vulnerability checks: a vulnerable package is reported even when the setup is clean.
            var outdated = await OutdatedReportBuilder.BuildAsync(root, new ProcessPackageRunner(), new ProcessCommandRunner(), new NuGetPackageSupport(PackageTools.SharedHttp), ct);
            return Json(new { ok = true, count = findings.Count, findings, outdated });
        }
        catch (DirectoryNotFoundException ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Show the gate steps for a repo without running them. mode full (default): the full-gate.md steps or the detected steps. " +
                 "mode lite: the lite-gate.md steps for the changed files.")]
    public static async Task<string> GatePlan(
        [Description("Repo root")] string root,
        [Description("full (default) or lite")] string? mode = null,
        CancellationToken ct = default)
    {
        try
        {
            var gateMode = GatePlanner.ParseMode(mode);
            var warnings = new List<string>();
            var steps = gateMode == GateMode.Lite ? await LiteStepsAsync(root, warnings, ct) : GatePlanner.Plan(root, warnings);
            var commands = steps.Select(s => s.Tool + " " + string.Join(" ", s.Arguments)).ToList();

            // The gate commands this repo's rules name that no planned step runs. They describe the full gate only.
            var repo = gateMode == GateMode.Full ? AiDevHelpers.Common.RepoSettingsFile.FindRepoRootFromFolder(root) : null;
            var required = repo is null ? [] : AiDevHelpers.Common.RepoRulesFile.Read(repo).GateCommands;
            // The update step replaces the old dotnet "list outdated" command, and an opted-out repo drops it, so a rule naming it
            // asks for nothing. Other outdated commands (pip, npm) are still required.
            required = required.Where(c => !(c.Contains("dotnet", StringComparison.Ordinal) && c.Contains("--outdated", StringComparison.Ordinal))).ToList();
            return Json(new
            {
                ok = true,
                mode = gateMode.ToString().ToLowerInvariant(),
                steps = steps.Select(s => new { name = s.Name, command = s.CommandText, kind = s.Kind.ToString(), allowFailure = s.AllowFailure }),
                warnings,
                missingRequiredCommands = AiDevHelpers.Helpers.SourceControlHelper.RuleGuard.MissingGateCommands(required, commands),
            });
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or InvalidOperationException or ArgumentException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [DangerousTool(DangerLevel.High)]
    [Description("Run the gate for a repo, step by step, and stop at the first failure. Both modes commit locally and push nothing. " +
                 "mode full (default) updates NuGet packages one at a time, one commit each, then runs the full gate; a repo with " +
                 "uncommitted changes is not updated. mode lite first commits the pending changes ('Lite gate: pending changes'), then " +
                 "runs the lite-gate.md steps for the changed files and updates packages the same way. When the checks fail after an " +
                 "update, the package commits are reverted newest first (git revert) until they pass. A protected branch gets no commit " +
                 "and no update.")]
    public static async Task<string> GateRun(
        [Description("Repo root")] string root,
        [Description("full (default) or lite")] string? mode = null,
        CancellationToken ct = default)
    {
        try
        {
            var gateMode = GatePlanner.ParseMode(mode);
            var warnings = new List<string>();
            var folder = Path.GetFullPath(root);
            var results = await Gate.RunAsync(
                folder,
                gateMode,
                token => GitChangedFiles.OfAsync(folder, token, warnings),
                new GateStepRouter(new GateProcessRunner(), new ProcessElevRunner()),
                new GateCommitter(folder),
                new GatePackageUpdater(folder, new ProcessPackageRunner(), new NuGetPackageSupport(PackageTools.SharedHttp)),
                new GateToolRunner(),
                warnings,
                gateMode == GateMode.Lite ? await MsBuildLocator.FindAsync(ct) : null,
                ct,
                (changed, _) => GateAffectedTests.OfAsync(folder, changed));
            var passed = results.All(r => r.Passed);
            return Json(new
            {
                ok = passed,
                mode = gateMode.ToString().ToLowerInvariant(),
                warnings,
                steps = results.Select(r => new { name = r.Name, command = r.Command, passed = r.Passed, skipped = r.Skipped, exitCode = r.ExitCode, output = Tail(r.Output) }),
            });
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or InvalidOperationException or ArgumentException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    private static async Task<IReadOnlyList<GateStep>> LiteStepsAsync(string root, List<string> warnings, CancellationToken ct)
    {
        var changed = await GitChangedFiles.OfAsync(root, ct, warnings);
        var affected = await GateAffectedTests.OfAsync(root, changed);
        return LitePlanner.Plan(root, changed, affected, warnings, await MsBuildLocator.FindAsync(ct));
    }

    private static string Tail(string text) => TextLimit.Tail(text, 4000);

    private static string Json(object value) => JsonSerializer.Serialize(value);
}

/// <summary>The affected test projects, from test_affected, as root-relative paths with forward slashes.</summary>
internal static class GateAffectedTests
{
    public static async Task<IReadOnlyList<string>> OfAsync(string root, IReadOnlyList<string> changed)
    {
        using var reply = JsonDocument.Parse(await TestingTools.TestAffected(root, [.. changed]));
        if (!reply.RootElement.GetProperty("ok").GetBoolean())
        {
            throw new InvalidOperationException(reply.RootElement.GetProperty("error").GetString());
        }

        var full = Path.GetFullPath(root);
        return reply.RootElement.GetProperty("projects").EnumerateArray()
            .Select(p => Path.GetRelativePath(full, Path.GetFullPath(p.GetProperty("project").GetString()!, full)).Replace('\\', '/'))
            .ToList();
    }
}

/// <summary>
/// Updates one package at a time with <c>dotnet add package</c>, never through an IDE (a bridge action keeps writing after a cancel).
/// The tools report no written files, so each apply is compared with a copy of the repo's project, props, targets and lock files.
/// </summary>
internal sealed class GatePackageUpdater(string root, IPackageRunner runner, IPackageSupport support) : IPackageUpdater
{
    // One updater serves one gate run, so the slow outdated listing is read once per repo.
    private readonly PackageApplyService _service = new(new CachedListingRunner(runner), support);

    // The files as they were before an apply, keyed by repo and package. A null value is a file that did not exist.
    private readonly Dictionary<string, Dictionary<string, byte[]>> _snapshots = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default)
    {
        var repo = step.WorkingDirectory ?? root;
        var restore = await new PackageRestorer(runner).RestoreAsync(repo, step.Arguments[0], ct);
        if (!restore.Ok)
        {
            throw new InvalidOperationException(restore.Output);
        }

        var plan = await _service.PlanAsync(repo, Options(step, null), ct);
        return plan.Changes.Select(c => c.Package).Concat(plan.Skipped.Select(s => s.Package))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<PackageApply> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default)
    {
        var repo = step.WorkingDirectory ?? root;
        var plan = await _service.PlanAsync(repo, Options(step, packageId), ct);
        if (plan.Changes.Count == 0)
        {
            var why = string.Join(" ", plan.Skipped.Select(s => s.Note).Distinct());
            return new PackageApply(PackageApplyResult.Skipped, why.Length > 0 ? why : Strings.Get("GatePackageNothingToDo"));
        }

        var before = await SnapshotAsync(step, repo, ct);
        _snapshots[Key(repo, packageId)] = before;
        var outcome = await _service.ConfirmAsync(plan.Token, null, ct);
        ct.ThrowIfCancellationRequested();
        if (!outcome.Ok)
        {
            var errors = string.Join(" ", outcome.Results.Where(r => !r.Ok).Select(r => r.Error));
            return new PackageApply(PackageApplyResult.Failed, outcome.Error ?? errors);
        }

        var after = await SnapshotAsync(step, repo, ct);
        var written = before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(f => !before.TryGetValue(f, out var old) || !after.TryGetValue(f, out var now) || !old.AsSpan().SequenceEqual(now))
            .ToList();
        if (written.Count == 0)
        {
            return new PackageApply(PackageApplyResult.Skipped, Strings.Get("GatePackageNothingToDo"));
        }

        var projects = plan.Changes.SelectMany(c => c.Projects ?? [c.Project])
            .Select(p => Path.GetRelativePath(repo, Path.GetFullPath(p, repo)).Replace('\\', '/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new PackageApply(PackageApplyResult.Applied, null, plan.Changes[0].Current, plan.Changes[0].Version, written, projects);
    }

    public async Task<IReadOnlyList<string>> RestoreAsync(GateStep step, string packageId, CancellationToken ct = default)
    {
        var repo = step.WorkingDirectory ?? root;
        if (!_snapshots.TryGetValue(Key(repo, packageId), out var before))
        {
            return [];
        }

        var after = await SnapshotAsync(step, repo, ct);
        var changed = new List<string>();
        var failed = new List<string>();
        foreach (var file in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(repo, file);
            var existed = before.TryGetValue(file, out var old);
            if (existed && after.TryGetValue(file, out var now) && old.AsSpan().SequenceEqual(now))
            {
                continue;
            }

            // Every file is tried, so one locked file does not leave the others changed.
            try
            {
                if (existed)
                {
                    await File.WriteAllBytesAsync(path, old!, ct);
                }
                else
                {
                    File.Delete(path);
                }

                changed.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(file + ": " + ex.Message);
            }
        }

        // A commit that failed can leave the package's files staged.
        if (changed.Count > 0)
        {
            var reset = await CommandRunner.RunAsync(new CommandRequest { FileName = "git", Arguments = ["reset", "-q", "--", .. changed], WorkingDirectory = repo }, ct);
            if (!reset.Launched || reset.ExitCode != 0)
            {
                failed.Add(reset.StdErr.Trim());
            }
        }

        if (failed.Count > 0)
        {
            throw new IOException(string.Join("; ", failed));
        }

        return changed;
    }

    private static string Key(string repo, string packageId) => repo + "|" + packageId;

    private static List<string> Excluded(GateStep step) =>
        step.Arguments.Zip(step.Arguments.Skip(1)).Where(p => p.First == "--exclude").Select(p => p.Second).ToList();

    private static PackagePlanOptions Options(GateStep step, string? packageId) =>
        new(packageId is null ? null : [packageId], ExcludedFolders: Excluded(step), Solution: step.Arguments[0]);

    // Git's own file list leaves out ignored files (restore writes under obj/) and the content of submodules.
    private static async Task<Dictionary<string, byte[]>> SnapshotAsync(GateStep step, string repo, CancellationToken ct)
    {
        var result = await CommandRunner.RunAsync(
            new CommandRequest { FileName = "git", Arguments = ["ls-files", "-z", "--cached", "--others", "--exclude-standard"], WorkingDirectory = repo }, ct);
        if (!result.Launched || result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.StdErr.Trim());
        }

        var excluded = Excluded(step).Select(f => f.TrimEnd('/') + "/").ToList();
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in result.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim('\r', '\n')))
        {
            var candidate = file.Length > 0
                && (Path.GetExtension(file).ToLowerInvariant() is ".csproj" or ".props" or ".targets"
                    || Path.GetFileName(file).Equals("packages.lock.json", StringComparison.OrdinalIgnoreCase))
                && !file.Split('/').Any(s => s is "bin" or "obj")
                && !excluded.Any(e => file.StartsWith(e, StringComparison.OrdinalIgnoreCase));
            var path = Path.Combine(repo, file);
            if (candidate && File.Exists(path))
            {
                files[file] = await File.ReadAllBytesAsync(path, ct);
            }
        }

        return files;
    }
}

/// <summary>The gate's git writes. All are local: nothing is pushed and no branch is made or changed.</summary>
internal sealed class GateCommitter(string root) : ICommitter
{
    private const string Gitlink = "160000";
    private const string Absent = "000000";

    private sealed record StagedLink(string Path, string OldMode, string NewMode);

    public async Task<bool> IsPendingAsync(string repo, CancellationToken ct = default)
    {
        var excluded = GateRepoOptions.Read(repo).ExcludedSubmodules.Select(f => f.TrimEnd('/')).ToList();
        var status = await RequireAsync(repo, ct, "status", "--porcelain", "-z", "--ignore-submodules=none");
        return status.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Any(entry => entry.Length < 4 || !excluded.Contains(entry[3..], StringComparer.OrdinalIgnoreCase));
    }

    public async Task<string?> BlockedAsync(string repo, CancellationToken ct = default)
    {
        var gitDir = await RequireAsync(repo, ct, "rev-parse", "--absolute-git-dir");
        var name = Name(repo);
        var operation = new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-merge", "rebase-apply" }
            .FirstOrDefault(marker => Path.Exists(Path.Combine(gitDir, marker)));
        if (operation is not null)
        {
            return Strings.Format("GateOperationInProgress", name, operation);
        }

        return (await RequireAsync(repo, ct, "ls-files", "-u")).Length > 0 ? Strings.Format("GateUnmergedFiles", name) : null;
    }

    public async Task<IReadOnlyList<CommitResult>> CommitLiteAsync(string repoRoot, IReadOnlyList<string> skipPaths, CancellationToken ct = default)
    {
        var excluded = GateRepoOptions.Read(repoRoot).ExcludedSubmodules.Select(f => f.TrimEnd('/')).ToList();
        var skip = skipPaths.Select(p => p.TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Skipped(string path) =>
            skip.Contains(path) || excluded.Any(e => (path + "/").StartsWith(e + "/", StringComparison.OrdinalIgnoreCase));

        string Folder(string path) => Path.Combine(repoRoot, path.Replace('/', Path.DirectorySeparatorChar));
        var submodules = GateSubmodules.AllPaths(repoRoot).Where(p => Path.Exists(Path.Combine(Folder(p), ".git"))).ToList();

        // Innermost first, the superproject (the empty path) last.
        var repos = submodules.OrderByDescending(p => p.Length).Append(string.Empty).ToList();

        // Every refusal is found before the first commit, so a refusal leaves no half-committed tree.
        foreach (var path in repos)
        {
            var blocked = await BlockedAsync(Folder(path), ct);
            if (blocked is null)
            {
                var link = (await StagedLinksAsync(Folder(path), ct))
                    .FirstOrDefault(l => (l.OldMode == Absent || l.NewMode == Absent) && Skipped(Join(path, l.Path)));
                blocked = link is null ? null : Strings.Format("GateStagedSubmodule", Label(path), Join(path, link.Path));
            }

            if (blocked is not null)
            {
                return [new CommitResult(Label(path), false, blocked)];
            }
        }

        var results = new List<CommitResult>();
        var committed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in repos.Where(p => p.Length == 0 || !Skipped(p)))
        {
            if (ct.IsCancellationRequested)
            {
                results.Add(new CommitResult(Label(path), false, Strings.Get("GateCommitCancelled")));
                break;
            }

            var folder = Folder(path);
            var notes = new List<string>();

            // Only the gate's own child commits may move a pointer, so a pointer someone else staged is taken out again.
            foreach (var link in await StagedLinksAsync(folder, CancellationToken.None))
            {
                if (link.OldMode == Gitlink && link.NewMode == Gitlink)
                {
                    await RequireAsync(folder, CancellationToken.None, "reset", "-q", "--", link.Path);
                    notes.Add(Strings.Format("GateUnstagedPointer", Label(path), Join(path, link.Path)));
                }
            }

            var links = (await RequireAsync(folder, CancellationToken.None, "ls-files", "-s", "-z"))
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.StartsWith(Gitlink, StringComparison.Ordinal))
                .Select(line => line[(line.IndexOf('\t') + 1)..])
                .ToList();
            var add = await RunAsync(folder, CancellationToken.None, ["add", "-A", "--", ".", .. links.Select(l => ":(exclude,literal)" + l)]);
            if (add.Ok)
            {
                foreach (var child in links.Where(l => committed.Contains(Join(path, l))))
                {
                    await RequireAsync(folder, CancellationToken.None, "add", "-f", "--", child);
                }
            }

            string? sha = null;
            var failure = add.Ok ? null : add.Error;
            if (failure is null && !(await RunAsync(folder, CancellationToken.None, ["diff", "--cached", "--quiet", "--ignore-submodules=none"])).Ok)
            {
                // Not cancellable: a killed commit leaves index.lock behind.
                var commit = await RunAsync(folder, CancellationToken.None, ["commit", "-q", "-m", Strings.Get("GateLiteCommitMessage")]);
                if (commit.Ok)
                {
                    sha = await HeadAsync(folder, CancellationToken.None);
                    committed.Add(path);
                }
                else
                {
                    failure = commit.Error;
                }
            }

            if (sha is not null || failure is not null || notes.Count > 0)
            {
                results.Add(new CommitResult(Label(path), failure is null, failure, sha, notes));
            }

            if (failure is not null)
            {
                break;
            }
        }

        // A commit under a skipped parent has no pointer to it.
        foreach (var child in committed.Where(c => c.Length > 0))
        {
            var parent = submodules.Where(p => child.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase)).MaxBy(p => p.Length);
            if (parent is not null && Skipped(parent))
            {
                results.Add(new CommitResult(child, true, Notes: [Strings.Format("GateUnpinnedCommit", child, parent)]));
            }
        }

        return results;
    }

    public async Task<string> CommitPackageAsync(GateStep step, string packageId, PackageApply change, CancellationToken ct = default)
    {
        var repo = step.WorkingDirectory ?? root;
        var files = change.Files ?? [];
        await RequireAsync(repo, ct, ["add", "-A", "--", .. files]);
        var message = Strings.Format("GatePackageCommit", packageId, change.OldVersion, change.NewVersion);
        ct.ThrowIfCancellationRequested();

        // Path-limited, so anything else already staged stays out of this commit.
        await RequireAsync(repo, CancellationToken.None, ["commit", "-q", "-m", message, "--", .. files]);
        return await HeadAsync(repo, CancellationToken.None);
    }

    public Task<string> HeadAsync(string repo, CancellationToken ct = default) => RequireAsync(repo, ct, "rev-parse", "HEAD");

    public async Task<string?> RevertAsync(string repo, string sha, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var clean = (await RunAsync(repo, CancellationToken.None, ["diff", "--cached", "--quiet"])).Ok;

        // Not cancellable once started: a killed revert leaves index.lock or a half revert.
        var revert = await RunAsync(repo, CancellationToken.None, ["revert", "--no-edit", sha]);
        if (revert.Ok)
        {
            return null;
        }

        if (!(await RunAsync(repo, CancellationToken.None, ["revert", "--abort"])).Ok && clean)
        {
            // A rejecting commit hook leaves the reverted files staged with nothing to abort. The index was clean, so every
            // staged file is the revert's own, and git does not start over an edited one.
            var staged = (await RequireAsync(repo, CancellationToken.None, "diff", "--cached", "--name-only", "-z", "--no-renames"))
                .Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (staged.Length > 0)
            {
                await RequireAsync(repo, CancellationToken.None, ["restore", "--source=HEAD", "--staged", "--worktree", "--", .. staged.Select(p => ":(literal)" + p)]);
            }
        }

        return revert.Error;
    }

    private static string Label(string path) => path.Length == 0 ? "." : path;

    private static string Join(string parent, string child) => parent.Length == 0 ? child : parent + "/" + child;

    private string Name(string repo) => Label(Path.GetRelativePath(root, repo).Replace('\\', '/') is var p && p == "." ? string.Empty : p);

    private static async Task<IReadOnlyList<StagedLink>> StagedLinksAsync(string repo, CancellationToken ct)
    {
        // -z alternates ":old new sha sha status" and the path.
        var parts = (await RequireAsync(repo, ct, "diff", "--cached", "--raw", "-z", "--no-renames", "--ignore-submodules=none"))
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var links = new List<StagedLink>();
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var fields = parts[i].TrimStart(':').Split(' ');
            if (fields[0] == Gitlink || fields[1] == Gitlink)
            {
                links.Add(new StagedLink(parts[i + 1], fields[0], fields[1]));
            }
        }

        return links;
    }

    private static async Task<(bool Ok, string Output, string Error)> RunAsync(string repo, CancellationToken ct, IReadOnlyList<string> args)
    {
        var result = await CommandRunner.RunAsync(new CommandRequest { FileName = "git", Arguments = args.ToList(), WorkingDirectory = repo }, ct);
        var error = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return (result.Launched && result.ExitCode == 0, result.StdOut.Trim(), error.Trim());
    }

    private static async Task<string> RequireAsync(string repo, CancellationToken ct, params string[] args)
    {
        var result = await RunAsync(repo, ct, args);
        return result.Ok ? result.Output : throw new InvalidOperationException(Strings.Format("GitChangedFilesFailed", string.Join(" ", args), result.Error));
    }
}

/// <summary>Runs a lite tool step with the MCP tool of the same name. Its arguments are key=value pairs.</summary>
internal sealed class GateToolRunner : IGateToolRunner
{
    public async Task<string> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
    {
        var arguments = step.Arguments
            .Select(a => a.Split('=', 2))
            .Where(a => a.Length == 2)
            .ToDictionary(a => a[0], a => a[1], StringComparer.OrdinalIgnoreCase);
        var root = arguments.GetValueOrDefault("root", workingDirectory);

        return step.Tool switch
        {
            "lint_check" => await LintTools.LintCheck(root),
            "resx_check" => LocalizationTools.ResxCheck(root),
            "localization_sync_check" => LocalizationTools.LocalizationSyncCheck(root),
            "string_scan" => LocalizationTools.StringScan(arguments.GetValueOrDefault("path", root)),
            "project_audit" => ProjectTools.ProjectAudit(root),
            "test_affected" => await TestingTools.TestAffected(root),
            "run_tests" => await RunTestsAsync(arguments.GetValueOrDefault("project"), root, ct),
            _ => JsonSerializer.Serialize(new { ok = false, error = Strings.Format("GateUnknownTool", step.Tool) }),
        };
    }

    // The run_tests tool needs an IDE and its Test Explorer; a gate step tests with dotnet instead.
    private static async Task<string> RunTestsAsync(string? project, string root, CancellationToken ct)
    {
        List<string> arguments = ["test", "-c", "Debug", "--filter", "Category!=Tpm"];
        if (project is not null)
        {
            arguments.Add(project);
        }

        var run = await CommandRunner.RunAsync(new CommandRequest { FileName = "dotnet", Arguments = arguments, WorkingDirectory = root }, ct);
        return JsonSerializer.Serialize(new
        {
            ok = run.Launched,
            passed = run.Launched && run.ExitCode == 0,
            output = TextLimit.Tail(run.StdOut + run.StdErr, 4000),
        });
    }
}

/// <summary>
/// The changed paths for the lite gate: the working tree against the base the branch rule picks, plus untracked files.
/// A git call that fails is an error, so a broken read never looks like "nothing changed".
/// </summary>
/// <summary>Finds MSBuild.exe with vswhere, Visual Studio's locator. Null when vswhere or MSBuild is not installed.</summary>
internal static class MsBuildLocator
{
    public static async Task<string?> FindAsync(CancellationToken ct)
    {
        var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere))
        {
            return null;
        }

        var args = new List<string> { "-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-find", @"MSBuild\**\Bin\MSBuild.exe" };
        var result = await CommandRunner.RunAsync(new CommandRequest { FileName = vswhere, Arguments = args, WorkingDirectory = Environment.SystemDirectory }, ct);
        var found = result.Launched && result.ExitCode == 0 ? LitePlanner.MsBuildFromVswhere(result.StdOut) : null;
        return found is not null && File.Exists(found) ? found : null;
    }
}

internal static class GitChangedFiles
{
    public static async Task<IReadOnlyList<string>> OfAsync(string root, CancellationToken ct, List<string>? warnings = null)
    {
        var hasHead = (await GitAsync(root, ct, "rev-parse", "--verify", "--quiet", "HEAD")).Ok;
        var hasParent = (await GitAsync(root, ct, "rev-parse", "--verify", "--quiet", "HEAD~1")).Ok;
        var name = (await GitAsync(root, ct, "rev-parse", "--abbrev-ref", "HEAD")).Text;
        var branch = name is null or "HEAD" ? null : name;
        var wipExists = (await GitAsync(root, ct, "rev-parse", "--verify", "--quiet", "wip")).Ok;
        var dirty = !string.IsNullOrWhiteSpace((await GitAsync(root, ct, "status", "--porcelain")).Text);

        var isProtected = GateRepoOptions.Read(root).IsProtected(branch);
        var rule = ChangedFilesBase.Choose(branch, wipExists, dirty, hasHead, hasParent, isProtected);
        // --no-renames lists a renamed file under both its old and new path, so the old path's deletion counts.
        var baseRef = rule switch
        {
            ChangedBase.MergeBaseWithWip => (await GitAsync(root, ct, "merge-base", "HEAD", "wip")).Text ?? "HEAD",
            ChangedBase.Head => "HEAD",
            ChangedBase.PreviousCommit => "HEAD~1",
            _ => EmptyTree,
        };
        var changed = new List<string>(baseRef == EmptyTree
            ? await LinesAsync(root, ct, "ls-files")
            : await LinesAsync(root, ct, "diff", "--name-only", "--no-renames", baseRef));
        changed.AddRange(await LinesAsync(root, ct, "ls-files", "--others", "--exclude-standard"));
        await AddSubmoduleFilesAsync(root, baseRef, changed, warnings, ct);
        return changed.Distinct(StringComparer.Ordinal).ToList();
    }

    private const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    /// <summary>
    /// Each submodule is compared with the gitlink in its parent's base commit, parents first. Its files replace its folder path in
    /// the list; a pin that moved with no file change keeps the folder path.
    /// </summary>
    private static async Task AddSubmoduleFilesAsync(string root, string rootBase, List<string> changed, List<string>? warnings, CancellationToken ct)
    {
        var excluded = GateRepoOptions.Read(root).ExcludedSubmodules;
        var bases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [string.Empty] = rootBase };
        foreach (var sub in GateSubmodules.Discover(root).OrderBy(s => s.Length))
        {
            var parent = bases.Keys.Where(k => k.Length > 0 && sub.StartsWith(k + "/", StringComparison.OrdinalIgnoreCase)).MaxBy(k => k.Length) ?? string.Empty;
            if (excluded.Contains(sub, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var folder = Path.Combine(root, sub.Replace('/', Path.DirectorySeparatorChar));
            if (!Path.Exists(Path.Combine(folder, ".git")))
            {
                warnings?.Add(Strings.Format("GateSubmoduleUninitialised", sub));
                continue;
            }

            var parentFolder = Path.Combine(root, parent.Replace('/', Path.DirectorySeparatorChar));
            var relative = parent.Length == 0 ? sub : sub[(parent.Length + 1)..];
            var entry = bases[parent] == EmptyTree ? null : (await LinesAsync(parentFolder, ct, "ls-tree", bases[parent], "--", relative)).FirstOrDefault();
            var pin = entry is not null && entry.StartsWith("160000 ", StringComparison.Ordinal) ? entry.Split(' ', '\t')[2] : EmptyTree;
            if (pin != EmptyTree && !(await GitAsync(folder, ct, "cat-file", "-e", pin + "^{commit}")).Ok)
            {
                throw new InvalidOperationException(Strings.Format("GateSubmoduleCommitMissing", sub, pin));
            }

            bases[sub] = pin;
            var files = (await LinesAsync(folder, ct, "diff", "--name-only", "--no-renames", pin))
                .Concat(await LinesAsync(folder, ct, "ls-files", "--others", "--exclude-standard"))
                .Select(f => sub + "/" + f)
                .ToList();
            if (files.Count > 0)
            {
                changed.Remove(sub);
                changed.AddRange(files);
            }
        }
    }

    private static async Task<(bool Ok, string? Text)> GitAsync(string root, CancellationToken ct, params string[] args)
    {
        var result = await CommandRunner.RunAsync(new CommandRequest { FileName = "git", Arguments = args.ToList(), WorkingDirectory = root }, ct);
        return result.Launched && result.ExitCode == 0 ? (true, result.StdOut.Trim()) : (false, null);
    }

    private static async Task<IReadOnlyList<string>> LinesAsync(string root, CancellationToken ct, params string[] args)
    {
        // core.quotepath off: git would otherwise quote and escape a non-ASCII name, which then matches no project.
        var result = await CommandRunner.RunAsync(new CommandRequest { FileName = "git", Arguments = ["-c", "core.quotepath=false", .. args], WorkingDirectory = root }, ct);
        if (!result.Launched || result.ExitCode != 0)
        {
            throw new InvalidOperationException(Strings.Format("GitChangedFilesFailed", string.Join(" ", args), result.StdErr.Trim()));
        }

        return result.StdOut.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(l => l.Replace('\\', '/')).ToList();
    }
}

/// <summary>Runs one gate step through cmd, so npm and pip (which are .cmd on Windows) resolve.</summary>
internal sealed class GateProcessRunner : IGateRunner
{
    public async Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
    {
        // A full path to an exe (MSBuild) starts directly, so cmd never reinterprets %, & or ^ in its arguments.
        var direct = Path.IsPathRooted(step.Tool) && step.Tool.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var arguments = direct ? new List<string>() : new List<string> { "/d", "/c", step.Tool };
        arguments.AddRange(step.Arguments);

        var result = await CommandRunner.RunAsync(
            new CommandRequest { FileName = direct ? step.Tool : "cmd.exe", Arguments = arguments, WorkingDirectory = workingDirectory },
            ct);
        if (!result.Launched)
        {
            throw new InvalidOperationException(Strings.Format("CouldNotStart", step.Tool));
        }

        return (result.ExitCode, result.StdOut + result.StdErr);
    }
}

/// <summary>
/// Sends a gate step that elevates (<c>scripts/gate-tpm.ps1</c>) through the broker, so the person approves the script once in the broker
/// instead of a raw UAC prompt. Every other step runs as a plain process.
/// </summary>
public sealed class GateStepRouter(IGateRunner plain, IElevRunner broker) : IGateRunner
{
    private const string ElevatedScript = "scripts/gate-tpm.ps1";

    public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
    {
        var script = step.Arguments.FirstOrDefault(a => a.Replace('\\', '/').EndsWith(ElevatedScript, StringComparison.OrdinalIgnoreCase));
        if (script is null)
        {
            return plain.RunAsync(step, workingDirectory, ct);
        }

        return RunThroughBrokerAsync(script.Replace('\\', '/'), workingDirectory, ct);
    }

    private async Task<(int ExitCode, string Output)> RunThroughBrokerAsync(string script, string workingDirectory, CancellationToken ct)
    {
        // The allowlist entry for gate-tpm.ps1 requires "-Root <repo>"; an empty argument list is refused.
        var result = await broker.RunAsync(workingDirectory, script, ["-Root", workingDirectory], ct);
        return (result.ExitCode, result.Output);
    }
}
