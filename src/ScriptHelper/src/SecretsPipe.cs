using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>What the tray hands the elevated helper: a typed value, a passphrase or an export file. Never an argument, variable or file.</summary>
public sealed record SecretsPayload(string? Value = null, string? Passphrase = null, string? Blob = null);

/// <summary>What the helper answers. It holds no value; <see cref="Blob"/> is a sealed export.</summary>
public sealed record SecretsReply(bool Ok, string Message, string? Blob = null);

/// <summary>
/// The one-shot pipe between the tray (server) and the elevated helper (client). The tray sends only to the process it started, and the
/// helper reads only from the installed tray, so another process of the same user can neither take a value nor feed one in.
/// </summary>
public static class SecretsPipe
{
    private const int MaxChars = 6 * 1024 * 1024;

    /// <summary>The single instance of a new pipe. Fails if the name is taken, so nobody can have created it first.</summary>
    public static NamedPipeServerStream Create(string name)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    /// <summary>
    /// The tray's side: waits for the helper, checks that it is the process <paramref name="expectedClient"/> names, sends the payload and
    /// returns the reply. Null when anything else connects, or no reply comes. Keep the helper's process handle open while this runs, so
    /// its id cannot be reused.
    /// </summary>
    public static async Task<SecretsReply?> ServeAsync(NamedPipeServerStream pipe, Func<int> expectedClient, SecretsPayload payload, CancellationToken ct)
    {
        try
        {
            await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client != expectedClient())
            {
                pipe.Disconnect();
                return null;
            }

            await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload) + "\n"), ct).ConfigureAwait(false);
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
            var line = await ReadLineAsync(reader, ct).ConfigureAwait(false);
            return line is null ? null : JsonSerializer.Deserialize<SecretsReply>(line);
        }
        catch (Exception ex) when (ex is IOException or JsonException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// The helper's side: connects, checks that the server is the program at <paramref name="expectedServerImage"/>, reads the payload,
    /// handles it and replies. False, with nothing read, when the server is not that program or cannot be reached.
    /// </summary>
    public static bool Answer(string name, string expectedServerImage, Func<SecretsPayload, SecretsReply> handle, TimeSpan timeout)
    {
        try
        {
            using var limit = new CancellationTokenSource(timeout);
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            pipe.Connect(timeout);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || !IsProgram(server, expectedServerImage))
                return false;

            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
            var line = ReadLineAsync(reader, limit.Token).GetAwaiter().GetResult();
            if (line is null || JsonSerializer.Deserialize<SecretsPayload>(line) is not { } payload)
                return false;

            var reply = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(handle(payload)) + "\n");
            pipe.Write(reply);
            pipe.Flush();
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or JsonException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True when the pipe's server process is the program at <paramref name="image"/>.</summary>
    public static bool IsServer(NamedPipeClientStream pipe, string image) =>
        GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) && IsProgram(server, image);

    private static bool IsProgram(int processId, string image)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return string.Equals(process.MainModule?.FileName, image, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    private static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken ct)
    {
        var line = new StringBuilder();
        var buffer = new char[4096];
        while (line.Length <= MaxChars)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0)
                return null;

            var end = Array.IndexOf(buffer, '\n', 0, read);
            line.Append(buffer, 0, end < 0 ? read : end);
            if (end >= 0)
                return line.ToString();
        }

        return null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int clientProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int serverProcessId);
}
