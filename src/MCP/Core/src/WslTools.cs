using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiDevHelpers.Helpers.ModelServerHelper;
using AiDevHelpers.Helpers.WslHelper;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>WSL distributions: status, health, bash commands, debug-target setup, and plain-language requests planned by the local model.</summary>
[ToolCategory("containers-wsl")]
[McpServerToolType]
internal sealed class WslTools
{
    private static readonly WslService Service = new();

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [DangerousTool(DangerLevel.Critical)]
    [Description(
        "WSL actions. action: 'status' (distros, default, state), 'health' (OS, kernel, user, apt and sudo usable), " +
        "'run' (one bash command line via /bin/bash -c in the distro, timeoutSeconds 1-600), 'debug_setup' " +
        "(runtime dotnet, python or node; programPath as seen inside WSL; write=true with workspaceRoot creates " +
        ".vscode/launch.json only when it does not exist), or 'do' (request: plain language, turned into one command " +
        "by the local model). 'do' returns the plan first; a change to the system runs only with confirm=true, after " +
        "the user approves. 'run' and 'do' execute commands in the distro.")]
    public static async Task<string> Wsl(
        [Description("'status', 'health', 'run', 'debug_setup' or 'do'")] string action,
        [Description("Distribution name (see status). Omit for the default distribution.")] string? distro = null,
        [Description("run: the bash command line")] string? command = null,
        [Description("run: seconds before the command is killed (1-600, default 120)")] int timeoutSeconds = 120,
        [Description("debug_setup: 'dotnet', 'python' or 'node'")] string? runtime = null,
        [Description("debug_setup: program path as seen inside WSL")] string? programPath = null,
        [Description("debug_setup: workspace folder for .vscode/launch.json")] string? workspaceRoot = null,
        [Description("debug_setup: create .vscode/launch.json when it does not exist")] bool write = false,
        [Description("do: what to do in WSL, in plain language")] string? request = null,
        [Description("do: true only after the user approves a plan that changes the system")] bool confirm = false, [Description("Required: why this call is needed, in a sentence. The person sees it before approving; a call without it is refused.")] string reason = "",
        CancellationToken ct = default)
    {
        try
        {
            return action.Trim().ToLowerInvariant() switch
            {
                "status" => Json(await Service.StatusAsync(ct)),
                "health" => Json(await Service.HealthAsync(distro, ct)),
                "run" => Json(await Service.RunAsync(command ?? "", distro, timeoutSeconds, ct)),
                "debug_setup" => Json(await Service.DebugSetupAsync(runtime ?? "", programPath ?? "", distro, workspaceRoot, write, ct)),
                "do" => await DoAsync(request, distro, confirm, ct),
                _ => Json(new { ok = false, error = Strings.Get("WslUnknownAction") }),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    private static readonly Lazy<ModelServerClient> ModelClient = new(() => ModelServerClient.CreateDefault());

    private static readonly Regex PackageName = new(@"^[a-z0-9][a-z0-9+.\-]*$", RegexOptions.CultureInvariant);

    // Plans the request through the local model. Returns the plan unless it is confirm-gated and not confirmed.
    private static async Task<string> DoAsync(string? request, string? distro, bool confirm, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request))
        {
            return Json(new { ok = false, error = Strings.Get("WslDoRequestRequired") });
        }

        WslHealthResult health = await Service.HealthAsync(distro, ct);
        WslActionPlan plan = await WslActionPlanner.PlanAsync(ModelClient.Value, request, health.OsDescription, ct);
        object preview = new
        {
            kind = plan.Kind.ToString(),
            command = plan.Command,
            packages = plan.Packages,
            explanation = plan.Explanation,
            warning = plan.Warning,
        };

        if (plan.Kind == WslActionKind.Unknown)
        {
            return Json(new { ok = false, plan = preview, error = plan.Explanation });
        }

        if (plan.Packages.Any(p => !PackageName.IsMatch(p)))
        {
            string bad = plan.Packages.First(p => !PackageName.IsMatch(p));
            return Json(new { ok = false, plan = preview, error = Strings.Format("WslPackageNameInvalid", bad) });
        }

        if (plan.RequiresConfirmation && !confirm)
        {
            return Json(new { ok = true, executed = false, plan = preview, message = Strings.Get("WslDoConfirmNeeded") });
        }

        string command = plan.Kind switch
        {
            WslActionKind.AptInstall => "sudo apt-get install -y " + string.Join(' ', plan.Packages),
            WslActionKind.AptUpdate => "sudo apt-get update",
            WslActionKind.AptUpgrade => "sudo apt-get upgrade -y",
            _ => plan.Command,
        };

        WslRunResult run = await Service.RunAsync(command, distro, DefaultRunTimeoutSeconds, ct);
        return Json(new { ok = run.Ok, executed = true, plan = preview, result = run });
    }

    private const int DefaultRunTimeoutSeconds = WslService.DefaultRunTimeoutSeconds;

    private static string Json(object value) => JsonSerializer.Serialize(value, Options);
}
