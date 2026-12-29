using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Http;

/// <summary>
/// The tray's clicks on plugin buttons. The pipe is the signed-in user's only, and any program of that user can open it, so a
/// request counts only from the installed tray.
/// </summary>
public sealed partial class PluginActionPipe(PluginActions actions, IApprovalChannel? channel, Func<NamedPipeServerStream, bool> isTray)
{
    private const int Instances = 4;

    /// <summary>True when the process on the other end is the tray installed beside this program.</summary>
    public static bool IsInstalledTray(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var id))
        {
            return false;
        }

        try
        {
            using var client = Process.GetProcessById((int)id);
            return string.Equals(client.MainModule?.FileName, Path.Combine(AppContext.BaseDirectory, "AiDevHelpers.Tray.exe"), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Serves clicks until cancelled; an action that waits on a prompt does not hold up the next one.</summary>
    public async Task RunAsync(string pipeName, CancellationToken ct)
    {
        var first = Create(pipeName, firstInstance: true);
        await Task.WhenAll(Enumerable.Range(0, Instances).Select(i => ServeAsync(i == 0 ? first : Create(pipeName, firstInstance: false), ct))).ConfigureAwait(false);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using (pipe)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
                    using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
                    if (await ReadLineAsync(reader, ct).ConfigureAwait(false) is { } line && isTray(pipe)
                        && PluginActionWire.DecodeRequest(line) is var (plugin, action, repository))
                    {
                        var result = await actions.RunAsync(plugin, action, repository, channel, ct).ConfigureAwait(false);
                        await writer.WriteLineAsync(PluginActionWire.EncodeReply(result)).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // This connection gets no answer; the tray treats that as a failure.
                }
                finally
                {
                    if (pipe.IsConnected)
                    {
                        pipe.Disconnect();
                    }
                }
            }
        }
    }

    // Bounded, and not for ever: a client that sends no line does not keep an instance.
    private static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        var buffer = new char[PluginActionWire.MaxRequestCharacters];
        var used = 0;
        while (used < buffer.Length)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(used), limit.Token).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            var end = Array.IndexOf(buffer, '\n', used, read);
            used += read;
            if (end >= 0)
            {
                return new string(buffer, 0, end).TrimEnd('\r');
            }
        }

        return null;
    }

    private static NamedPipeServerStream Create(string pipeName, bool firstInstance)
    {
        var user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("No user SID for the plugin action pipe.");
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        var options = firstInstance ? PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance : PipeOptions.Asynchronous;
        return NamedPipeServerStreamAcl.Create(
            pipeName, PipeDirection.InOut, Instances, PipeTransmissionMode.Byte, options, inBufferSize: 0, outBufferSize: 0, pipeSecurity: security);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);
}
