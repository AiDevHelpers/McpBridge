using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using AiDevHelpers.Tray.Contracts;

namespace AiDevHelpers.Tray;

/// <summary>Sends the tray's verbs (quit, started) to the service over the tray pipe. Each send is one short line.</summary>
public static class QuitClient
{
    /// <summary>The line for one verb: the verb, this user's SID, and this session.</summary>
    public static string Message(TrayVerb verb, string sid, int session) => TrayMessage.Format(verb, sid, session);

    /// <summary>Sends a verb. False when the service is not listening or the send timed out; the caller decides what to show.</summary>
    public static bool Send(TrayVerb verb, TimeSpan? timeout = null, string? pipeName = null)
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (sid is null)
            {
                return false;
            }

            var session = Process.GetCurrentProcess().SessionId;
            using var pipe = new NamedPipeClientStream(".", pipeName ?? TrayMessage.PipeName, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect((int)(timeout ?? TimeSpan.FromSeconds(2)).TotalMilliseconds);
            using var writer = new StreamWriter(pipe) { AutoFlush = true };
            writer.Write(Message(verb, sid, session));
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
