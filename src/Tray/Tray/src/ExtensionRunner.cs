using System.Diagnostics;

namespace AiDevHelpers.Tray;

/// <summary>Runs a packaged extension install script as the signed-in user (not elevated) and returns its exit code and output.</summary>
public interface IScriptRunner
{
    Task<ElevatedResult> RunAsync(string scriptPath, string[] arguments, CancellationToken ct);
}

/// <summary>pwsh -File on a script in the package folder. Both extension scripts need PowerShell 7. A hung installer is killed after the limit.</summary>
public sealed class PwshScriptRunner : IScriptRunner
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    public Task<ElevatedResult> RunAsync(string scriptPath, string[] arguments, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo("pwsh.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-File", scriptPath }.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        return ToolProcess.RunAsync(startInfo, Limit, "PwshNotStarted", "ScriptTimeout", ct);
    }
}
