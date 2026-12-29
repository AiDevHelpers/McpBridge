using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using AiDevHelpers.MCP.Core.Services;
using PluginResult = AiDevHelpers.Plugins.Settings.ActionResult;

namespace AiDevHelpers.Tray;

/// <summary>The tray's side of a plugin button, and of a global setting change, which needs the elevated plugins command.</summary>
public static class PluginActionClient
{
    // The server gives the plugin two minutes and the person time to answer a prompt.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    public static async Task<PluginResult> RunAsync(string pipeName, string plugin, string action, string? repository, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(5000, limit.Token);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync(PluginActionWire.EncodeRequest(plugin, action, repository));
            var line = await reader.ReadLineAsync(limit.Token);
            return (line is null ? null : PluginActionWire.DecodeReply(line)) ?? NoAnswer();
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return NoAnswer();
        }
    }

    /// <summary>Runs the installed Host's command as administrator. A declined UAC prompt is a refusal.</summary>
    public static async Task<(bool Ok, string Message)> RunElevatedAsync(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "AiDevHelpers.Host.exe"))
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return (false, Strings.Get("PluginsElevationFailed"));
            }

            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? (true, string.Empty) : (false, Strings.Format("PluginsCommandFailed", process.ExitCode));
        }
        catch (Win32Exception)
        {
            return (false, Strings.Get("PluginsElevationFailed"));
        }
    }

    private static PluginResult NoAnswer() => new(false, Strings.Get("PluginsNoServer"));
}
