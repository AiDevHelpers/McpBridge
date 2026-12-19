using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AiDevHelpers.Common;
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
        if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle.DangerousGetHandle(), out uint session))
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
        var sid = ClientSid(pipe);
        if (sid is null)
        {
            log.LogWarning("Tray pipe: could not read the caller's SID from its process token.");
            return;
        }

        if (TrayPolicyWire.TryParse(text, out var changes))
        {
            var reply = Answer(pipe, changes, session);
            var bytes = Encoding.UTF8.GetBytes(reply + "\n");
            await pipe.WriteAsync(bytes, stoppingToken);
            await pipe.FlushAsync(stoppingToken);
            return;
        }

        if (TrayEditionWire.TryParse(text, out var edition))
        {
            var reply = AnswerEdition(pipe, edition, session);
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
        var caller = new PolicyCaller(image ?? string.Empty, InstalledTrayPath, IsActiveSession(session));
        var result = PolicyWriter.Write(PolicyFolder, changes, caller);
        return result.Ok ? "ok" : "refused " + result.Message;
    }

    /// <summary>Saves the machine-wide edition in ProgramData. Only the installed tray in an active logon session may write it.</summary>
    private static string AnswerEdition(NamedPipeServerStream pipe, string edition, uint session)
    {
        var image = ClientImagePath(pipe);
        var caller = new PolicyCaller(image ?? string.Empty, InstalledTrayPath, IsActiveSession(session));
        if (caller.ImagePath.Length == 0 || !string.Equals(caller.ImagePath, caller.InstalledTrayPath, StringComparison.OrdinalIgnoreCase) || !caller.SessionIsActive)
        {
            return "refused: only the installed tray in an active logon session may change the edition.";
        }

        if (!string.Equals(edition, "Normal", StringComparison.OrdinalIgnoreCase) && !string.Equals(edition, "Insiders", StringComparison.OrdinalIgnoreCase))
        {
            return "refused: edition must be Normal or Insiders.";
        }

        GlobalEdition.Write(GlobalEdition.DefaultPath, edition);
        return "ok";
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

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, uint session, int infoClass, out IntPtr buffer, out uint bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    private const int WTSConnectState = 8;
    private const int WTSActive = 0;

    /// <summary>True when the session is an active logon (at the console or over RDP). A disconnected session is not.</summary>
    private static bool IsActiveSession(uint session)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, WTSConnectState, out var buffer, out _))
        {
            return false;
        }

        try
        {
            return Marshal.ReadInt32(buffer) == WTSActive;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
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

    private const uint TokenQuery = 0x0008;
    private const int TokenUserClass = 1;

    /// <summary>
    /// The caller's user SID, read from the client process token. No impersonation: the pipe must not be impersonated before the
    /// message is read, and WindowsIdentity is not needed for a SID.
    /// </summary>
    private static string? ClientSid(NamedPipeServerStream pipe)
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
            if (!OpenProcessToken(process, TokenQuery, out var token))
            {
                return null;
            }

            try
            {
                GetTokenInformation(token, TokenUserClass, IntPtr.Zero, 0, out uint needed);
                var buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!GetTokenInformation(token, TokenUserClass, buffer, needed, out _))
                    {
                        return null;
                    }

                    var sidPointer = Marshal.ReadIntPtr(buffer);
                    if (!ConvertSidToStringSidW(sidPointer, out var text))
                    {
                        return null;
                    }

                    var sid = Marshal.PtrToStringUni(text);
                    LocalFree(text);
                    return sid;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, uint length, out uint returnLength);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr text);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
