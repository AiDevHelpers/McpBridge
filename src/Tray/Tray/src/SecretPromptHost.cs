using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AiDevHelpers.ScriptHelper.Core;

namespace AiDevHelpers.Tray;

/// <summary>
/// The tray's end of the secret prompt pipe. Only the signed-in user can connect. Each connection carries one request: the tray cleans
/// the text, asks the person through <c>decide</c>, and replies with the digest of what it showed. A prompt left unanswered, a request
/// already past its time, a failure and a line that is not a prompt all deny (no reply is a denial for the asker).
/// </summary>
public static class SecretPromptHost
{
    /// <summary>The longest a prompt waits for an answer, whatever time the request asks for.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(2);

    public static async Task RunAsync(string pipeName, Func<SecretPromptDisplay, TimeSpan, Task<bool>> decide, CancellationToken ct)
    {
        var pipe = Create(pipeName, firstInstance: true);
        NamedPipeServerStream? next = null;
        try
        {
            while (true)
            {
                next = Create(pipeName, firstInstance: false);
                try
                {
                    await ServeOnceAsync(pipe, decide, MaxWait, () => DateTime.UtcNow, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // No reply for this request; the broker takes that as a denial.
                }
                finally
                {
                    pipe.Dispose();
                }

                pipe = next;
                next = null;
            }
        }
        finally
        {
            next?.Dispose();
        }
    }

    public static async Task ServeOnceAsync(NamedPipeServerStream pipe, Func<SecretPromptDisplay, TimeSpan, Task<bool>> decide, TimeSpan maxWait, Func<DateTime> now, CancellationToken ct)
    {
        await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        var request = line is null ? null : SecretPromptWire.DecodeRequest(line);
        if (request is null)
        {
            return;
        }

        var display = SecretPromptText.Sanitize(request.Display);
        var remaining = request.ExpiresUtc - now();
        var wait = remaining < maxWait ? remaining : maxWait;
        var approved = false;
        if (wait > TimeSpan.Zero)
        {
            approved = await DecideWithinAsync(decide, display, wait, ct).ConfigureAwait(false);
        }

        await writer.WriteLineAsync(SecretPromptWire.Encode(new SecretPromptReply(request.Nonce, SecretPromptText.Digest(display), approved))).ConfigureAwait(false);
    }

    private static async Task<bool> DecideWithinAsync(Func<SecretPromptDisplay, TimeSpan, Task<bool>> decide, SecretPromptDisplay display, TimeSpan wait, CancellationToken ct)
    {
        try
        {
            var answer = decide(display, wait);
            var finished = await Task.WhenAny(answer, Task.Delay(wait, ct)).ConfigureAwait(false);
            return finished == answer && await answer.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private static NamedPipeServerStream Create(string pipeName, bool firstInstance)
    {
        var user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException(Strings.Get("SecretPromptNoUser"));
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        var options = PipeOptions.Asynchronous;
        if (firstInstance)
        {
            options |= PipeOptions.FirstPipeInstance;
        }

        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            options,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity: security);
    }
}
