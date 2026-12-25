using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Common.Processes;
using AiDevHelpers.Helpers.LintHelper;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Lint setup checks: .editorconfig against csproj NoWarn, tsconfig strict, ESLint and TSLint, dotnet format.</summary>
[ToolCategory("localization-lint")]
[McpServerToolType]
internal sealed class LintTools
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Check a folder's lint setup for mismatches: .editorconfig vs csproj NoWarn, tsconfig strict, ESLint flat config for TypeScript, deprecated TSLint, duplicate resource names. " +
                 "Set runDotnetFormat to also run 'dotnet format --verify-no-changes' on the root solution.")]
    public static async Task<string> LintCheck(
        [Description("Folder to check, usually the repo root")] string root,
        [Description("Run dotnet format --verify-no-changes on the root solution (slower)")] bool runDotnetFormat = false)
    {
        try
        {
            var findings = await new LintService(new LintProcessCommandRunner()).AnalyzeAsync(root, runDotnetFormat);
            return Json(new { ok = true, count = findings.Count, findings });
        }
        catch (DirectoryNotFoundException ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    [McpServerTool(ReadOnly = true)]
    [DangerousTool(DangerLevel.Low)]
    [Description("Run 'dotnet format --verify-no-changes' in a folder and group what it reports by rule, so the output stays short. " +
                 "Returns a clean result when nothing is left. When no model answers, returns the raw output, capped.")]
    public static async Task<string> LintFix(
        [Description("Folder with the solution to check")] string root,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(root))
        {
            return Json(new { ok = false, error = Strings.Format("DevLoopFolderMissing", root) });
        }

        var run = await CommandRunner.RunAsync(new CommandRequest
        {
            FileName = "dotnet",
            Arguments = ["format", "--verify-no-changes"],
            WorkingDirectory = root,
        }, ct);

        if (!run.Launched)
        {
            return Json(new { ok = false, error = Strings.Format("DevLoopLintNotRun", root, run.LaunchError) });
        }

        var raw = (run.StdOut + run.StdErr).Trim();
        if (run.ExitCode == 0 && raw.Length == 0)
        {
            return Json(new { ok = true, clean = true, summary = Strings.Get("DevLoopLintClean") });
        }

        var summary = await DevLoopDistiller.SummarizeAsync(DevLoopDistiller.Client.Value, Strings.Get("DevLoopLintInstruction"), raw, ct);
        return Json(new
        {
            ok = true,
            clean = false,
            exitCode = run.ExitCode,
            summary = summary ?? DevLoopDistiller.Capped(raw),
            summarized = summary is not null,
            note = summary is null ? Strings.Get("DevLoopModelUnavailable") : null,
        });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}

/// <summary>Runs a command and captures stdout and stderr together.</summary>
internal sealed class LintProcessCommandRunner : ICommandRunner
{
    public async Task<(int ExitCode, string Output)> RunAsync(string fileName, IReadOnlyList<string> arguments, string workingDirectory, CancellationToken ct = default)
    {
        var result = await CommandRunner.RunAsync(
            new CommandRequest { FileName = fileName, Arguments = arguments, WorkingDirectory = workingDirectory },
            ct);
        if (!result.Launched)
        {
            throw new InvalidOperationException(Strings.Format("CouldNotStart", fileName));
        }

        return (result.ExitCode, result.StdOut + result.StdErr);
    }
}
