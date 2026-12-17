using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AiDevHelpers.Tray.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace AiDevHelpers.Host;

/// <summary>
/// Listens on the tray pipe. A tray sends one line (quit or started). The service takes the caller's SID by impersonating
/// the pipe client and its session from the pipe, and ignores both in the message. Any signed-in user may connect; each
/// can only change their own quit record.
/// </summary>
public sealed class TrayPipeServer(TrayQuitStore store, ILogger<TrayPipeServer> log) : BackgroundService
{
    private const int MaxLineBytes = 256;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var pipe = Create();
                await pipe.WaitForConnectionAsync(stoppingToken);
                await HandleAsync(pipe, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "The tray pipe failed for one connection; listening again.");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    private async Task HandleAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        string? sid = null;
        try
        {
            pipe.RunAsClient(() => sid = WindowsIdentity.GetCurrent().User?.Value);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Tray pipe: could not read the caller's identity (step: impersonate).");
            throw;
        }

        if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle.DangerousGetHandle(), out uint session) || sid is null)
        {
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(ReadTimeout);
        var buffer = new byte[MaxLineBytes];
        int read;
        try
        {
            read = await pipe.ReadAsync(buffer.AsMemory(), timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            log.LogWarning(ex, "Tray pipe: no message read from the client (step: read; timeout {Timeout}s).", ReadTimeout.TotalSeconds);
            throw;
        }
        var line = Encoding.UTF8.GetString(buffer, 0, read);
        int end = line.IndexOf('\n');
        TrayPipeHandler.Handle(store, end < 0 ? line : line[..end], sid, session);
    }

    private static NamedPipeServerStream Create()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            TrayMessage.PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity: security);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientSessionId(IntPtr pipe, out uint clientSessionId);
}
