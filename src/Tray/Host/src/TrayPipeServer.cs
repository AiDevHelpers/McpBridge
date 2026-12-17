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
    private const int MaxLineBytes = 4096;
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
        var text = end < 0 ? line : line[..end];
        if (TrayPolicyWire.TryParse(text, out var changes))
        {
            var reply = Answer(pipe, changes, session);
            var bytes = Encoding.UTF8.GetBytes(reply + "\n");
            await pipe.WriteAsync(bytes, stoppingToken);
            await pipe.FlushAsync(stoppingToken);
            return;
        }

        TrayPipeHandler.Handle(store, text, sid, session);
    }

    /// <summary>Writes the policy for a setpolicy line. The caller is the process on the pipe, checked by PolicyWriter.</summary>
    private static string Answer(NamedPipeServerStream pipe, string changes, uint session)
    {
        var image = ClientImagePath(pipe);
        var caller = new PolicyCaller(image ?? string.Empty, InstalledTrayPath, session, ConsoleSessionId());
        var result = PolicyWriter.Write(PolicyFolder, changes, caller);
        return result.Ok ? "ok" : "refused " + result.Message;
    }

    /// <summary>The tray is installed beside the Host, so its exe is found from the Host's own folder.</summary>
    private static string InstalledTrayPath => Path.Combine(AppContext.BaseDirectory, "AiDevHelpers.Tray.exe");

    /// <summary>The policy folder the MCP server reads. Same location as ToolPolicyStore.DefaultPath in MCP.Core.</summary>
    private static string PolicyFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "mcp-http", "policy");

    /// <summary>The full image path of the process on the other end of the pipe, or null when it cannot be read.</summary>
    private static string? ClientImagePath(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint pid))
        {
            return null;
        }

        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? buffer.ToString(0, (int)size) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    private static uint ConsoleSessionId() => WTSGetActiveConsoleSessionId();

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
