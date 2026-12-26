using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace AiDevHelpers.Tray;

/// <summary>
/// Runs a package script elevated by asking Windows for UAC directly (ShellExecute runas), not through the scripthelper broker.
/// The script checks its own pin before it does anything. Output is not captured (the shell launch does not allow it); the
/// result is the exit code.
/// </summary>
public sealed class UacScriptRunner(string packageFolder) : IElevatedRunner
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    /// <summary>Builds the pwsh command line. Each argument is quoted with the Windows argv rules.</summary>
    public static string BuildArguments(string script, string[] args)
    {
        return "-NoProfile -ExecutionPolicy Bypass -File " + QuoteArgument(script) + string.Concat(args.Select(a => " " + QuoteArgument(a)));
    }

    /// <summary>
    /// Quotes one argument for the Windows command line (the argv rules pwsh uses). Backslashes before a quote are doubled,
    /// and so are the backslashes at the end of the value, so a trailing backslash cannot escape the closing quote.
    /// </summary>
    private static string QuoteArgument(string value)
    {
        var builder = new System.Text.StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in value)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            if (c == '"')
            {
                builder.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                builder.Append('\\', backslashes).Append(c);
            }

            backslashes = 0;
        }

        builder.Append('\\', backslashes * 2).Append('"');
        return builder.ToString();
    }

    public async Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct)
    {
        var script = Path.Combine(packageFolder, scriptPath);
        if (!File.Exists(script))
        {
            return new ElevatedResult(1, Strings.Format("ElevNotFound", script));
        }

        var arguments = BuildArguments(script, args);
        var startInfo = new ProcessStartInfo("pwsh.exe", arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ElevatedResult(1, Strings.Get("UacDeclined"));
        }

        if (process is null)
        {
            return new ElevatedResult(1, Strings.Get("ElevNotStarted"));
        }

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Limit);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new ElevatedResult(1, Strings.Get("ElevTimeout"));
            }

            return new ElevatedResult(process.ExitCode, process.ExitCode == 0 ? Strings.Get("ReinstallDone") : Strings.Get("ReinstallFailed"));
        }
    }
}
