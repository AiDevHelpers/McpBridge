using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace AiDevHelpers.Tray;

/// <summary>
/// The elev.exe command line for one script (unit 8.3). elev runs only scripts the project's .elevated.json lists and a person approved.
/// The tray never runs a script itself and never asks for administrator rights.
/// </summary>
public static class ElevCommand
{
    public static IReadOnlyList<string> RunArguments(string projectRoot, string script, IReadOnlyList<string> args) =>
        ["run", projectRoot, script, .. args];
}

/// <summary>Runs an approved script through elev.exe beside the tray and returns its exit code and output.</summary>
public sealed class ElevClientRunner(string elevExe, string projectRoot) : IElevatedRunner
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    public async Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct)
    {
        if (!File.Exists(elevExe))
        {
            return new ElevatedResult(1, $"elev.exe not found next to the tray ({elevExe}).");
        }

        var startInfo = new ProcessStartInfo(elevExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in ElevCommand.RunArguments(projectRoot, scriptPath, args))
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException("elev.exe did not start.");
        }
        catch (Win32Exception ex)
        {
            return new ElevatedResult(1, ex.Message);
        }

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Limit);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                process.Kill(entireProcessTree: true);
                return new ElevatedResult(1, "elev.exe did not finish within the time limit.");
            }

            var output = await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false);
            return new ElevatedResult(process.ExitCode, output.Trim());
        }
    }
}
