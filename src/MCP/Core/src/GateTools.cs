using AiDevHelpers.Common;
using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Common.Processes;
using AiDevHelpers.Helpers.GateHelper;
using AiDevHelpers.Helpers.PackageHelper;
using ModelContextProtocol.Server;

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
    [Description("Run the gate for a repo, step by step, and stop at the first failure. mode full (default) runs the full gate. " +
                 "mode lite runs the lite-gate.md steps for the changed files, tool steps included. " +
                 "Package updates are not applied by gate_run yet; they are listed as warnings.")]
    public static async Task<string> GateRun(
        [Description("Repo root")] string root,
        [Description("full (default) or lite")] string? mode = null,
        CancellationToken ct = default)
    {
        try
        {
            var gateMode = GatePlanner.ParseMode(mode);
            var warnings = new List<string>();
            var steps = gateMode == GateMode.Lite ? await LiteStepsAsync(root, warnings, ct) : GatePlanner.Plan(root, warnings);
            if (steps.Any(s => s.Kind == GateStepKind.PackageUpdate))
            {
                warnings.Add(Strings.Get("PackageUpdatesSkipped"));
                steps = steps.Where(s => s.Kind != GateStepKind.PackageUpdate).ToList();
            }

            var results = await GateRunner.RunAsync(steps, root, new GateStepRouter(new GateProcessRunner(), new ProcessElevRunner()), ct, toolRunner: new GateToolRunner());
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
