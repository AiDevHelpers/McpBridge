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
    [Description("Show the full gate steps for a repo without running them: the commands in .claude/reference/full-gate.md, or the steps detected from the stack.")]
    public static string GatePlan(
        [Description("Repo root")] string root)
    {
        try
        {
            var steps = GatePlanner.Plan(root);
            var commands = steps.Select(s => s.Tool + " " + string.Join(" ", s.Arguments)).ToList();

            // The gate commands this repo's rules name that no planned step runs.
            var repo = AiDevHelpers.Common.RepoSettingsFile.FindRepoRootFromFolder(root);
            var required = repo is null ? [] : AiDevHelpers.Common.RepoRulesFile.Read(repo).GateCommands;
            return Json(new
            {
                ok = true,
                steps = steps.Select(s => new { name = s.Name, command = s.Tool + " " + string.Join(" ", s.Arguments), allowFailure = s.AllowFailure }),
                missingRequiredCommands = AiDevHelpers.Helpers.SourceControlHelper.RuleGuard.MissingGateCommands(required, commands),
            });
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or InvalidOperationException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description("Run the full gate for a repo, step by step, and stop at the first failure. Runs build and test commands in the repo.")]
    public static async Task<string> GateRun(
        [Description("Repo root")] string root)
    {
        try
        {
            var results = await GateRunner.RunAsync(GatePlanner.Plan(root), root, new GateStepRouter(new GateProcessRunner(), new ProcessElevRunner()));
            var passed = results.All(r => r.Passed);
            return Json(new
            {
                ok = passed,
                steps = results.Select(r => new { name = r.Name, command = r.Command, passed = r.Passed, skipped = r.Skipped, exitCode = r.ExitCode, output = Tail(r.Output) }),
            });
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or InvalidOperationException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    private static string Tail(string text) => TextLimit.Tail(text, 4000);

    private static string Json(object value) => JsonSerializer.Serialize(value);
}

/// <summary>Runs one gate step through cmd, so npm and pip (which are .cmd on Windows) resolve.</summary>
internal sealed class GateProcessRunner : IGateRunner
{
    public async Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
    {
        var arguments = new List<string> { "/d", "/c", step.Tool };
        arguments.AddRange(step.Arguments);

        var result = await CommandRunner.RunAsync(
            new CommandRequest { FileName = "cmd.exe", Arguments = arguments, WorkingDirectory = workingDirectory },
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
