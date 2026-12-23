using AiDevHelpers.Common;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace AiDevHelpers.Tray;

/// <summary>
/// The scripthelper.exe command line for one script (unit 8.3). scripthelper runs only scripts the project's .aidevhelpers/elevated.json lists and a person approved.
/// The tray never runs a script itself and never asks for administrator rights.
/// </summary>
public static class ElevCommand
{
    public static IReadOnlyList<string> RunArguments(string projectRoot, string script, IReadOnlyList<string> args) =>
        ["run", projectRoot, script, .. args];
}

/// <summary>Runs an approved script through scripthelper.exe beside the tray and returns its exit code and output.</summary>
public sealed class ElevClientRunner(string elevExe, string projectRoot) : IElevatedRunner
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    public async Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct)
    {
        if (!File.Exists(elevExe))
        {
            return new ElevatedResult(1, Strings.Format("ElevNotFound", elevExe));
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

        return await ToolProcess.RunAsync(startInfo, Limit, "ElevNotStarted", "ElevTimeout", ct).ConfigureAwait(false);
    }
}

/// <summary>Runs a tool without a window, with a time limit, and returns its exit code and output. Shared by scripthelper and the extension scripts.</summary>
public static class ToolProcess
{
    public static async Task<ElevatedResult> RunAsync(ProcessStartInfo startInfo, TimeSpan limitAfter, string notStartedKey, string timeoutKey, CancellationToken ct)
    {
        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException(Strings.Get(notStartedKey));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return new ElevatedResult(1, ex.Message);
        }

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(limitAfter);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                ProcessStopper.Kill(process, "elevated client timeout");
                return new ElevatedResult(1, Strings.Get(timeoutKey));
            }

            var output = await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false);
            return new ElevatedResult(process.ExitCode, output.Trim());
        }
    }
}
