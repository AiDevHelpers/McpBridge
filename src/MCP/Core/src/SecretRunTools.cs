using System.ComponentModel;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Asks the broker to run a program with a secret, through scripthelper.exe. Only names go either way.</summary>
public interface IElevSecretRunner
{
    Task<ElevRunResult> RunSecretAsync(string projectRoot, string secret, string executable, string host, string delivery, IReadOnlyList<string> args, CancellationToken ct);
}

/// <summary>MCP surface for using a vault secret without seeing it.</summary>
[ToolCategory("process-exec")]
[McpServerToolType]
internal sealed class SecretRunTools(IElevSecretRunner runner)
{
    [McpServerTool(Name = "secret_run", ReadOnly = false, Destructive = true)]
    [DangerousTool(DangerLevel.Critical)]
    [Description(
        "Run a program with a secret from the vault, without seeing the value. The secret is named, never sent; the program gets it on " +
        "stdin or in an environment variable and its output is scrubbed. A use not approved in the tray asks the person there. " +
        "projectRoot is a registered repo; its .aidevhelpers/secrets.json lists the allowed uses.")]
    public async Task<string> SecretRun(
        string projectRoot,
        [Description("The secret's name.")] string secret,
        [Description("Full path of the .exe to run. Interpreters and build tools are refused.")] string executable,
        [Description("The host this use sends the secret to.")] string host,
        [Description("\"stdin\" (default) or \"env:NAME\".")] string delivery = "stdin",
        string[]? args = null,
        [Description("Required: why this call is needed, in a sentence. The person sees it before approving; a call without it is refused.")] string reason = "",
        CancellationToken ct = default)
    {
        if (new[] { projectRoot, secret, executable, host, delivery }.Any(string.IsNullOrWhiteSpace))
        {
            return Strings.Get("SecretRunNeedsArgs");
        }

        var result = await runner.RunSecretAsync(projectRoot, secret, executable, host, delivery, args ?? [], ct);
        return $"exit {result.ExitCode}{Environment.NewLine}{result.Output}";
    }
}
