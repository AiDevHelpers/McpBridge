using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>What the person is shown for one secret use. Every field is already escaped and cut by <see cref="SecretPromptText"/>.</summary>
public sealed record SecretPromptDisplay(string Secret, string Executable, string Arguments, string Host, string Delivery);

public sealed record SecretPromptRequest(string Nonce, SecretPromptDisplay Display, DateTime ExpiresUtc);

/// <summary>The tray's answer. <see cref="Digest"/> is the digest of the text it actually showed; the asker accepts an approval only when it equals its own.</summary>
public sealed record SecretPromptReply(string Nonce, string Digest, bool Approved);

/// <summary>
/// The text of a secret prompt. The command, arguments and host come from a repo the AI can write, so they are untrusted: control and
/// direction characters are replaced or dropped, and each field is cut. The digest covers exactly what is shown, so "Allow once"
/// is bound to the displayed command and cannot be reused for a different one.
/// </summary>
public static class SecretPromptText
{
    public const int MaxFieldChars = 300;

    public static SecretPromptDisplay Display(SecretUseRequest request) => new(
        Clean(request.Secret),
        Clean(request.ExecutablePath),
        Clean(string.Join(' ', request.Args)),
        Clean(request.Host),
        Clean(request.Delivery));

    /// <summary>True when a field of the request would be cut in the prompt, so the person could not see all of it.</summary>
    public static bool WouldCut(SecretUseRequest request) =>
        new[] { request.Secret, request.ExecutablePath, string.Join(' ', request.Args), request.Host, request.Delivery }.Any(f => f.Length > MaxFieldChars);

    /// <summary>Cleans a display that came off the wire. The tray shows and hashes this, never the raw fields.</summary>
    public static SecretPromptDisplay Sanitize(SecretPromptDisplay display) =>
        new(Clean(display.Secret), Clean(display.Executable), Clean(display.Arguments), Clean(display.Host), Clean(display.Delivery));

    /// <summary>SHA-256 over the five fields, each written with its length so a boundary cannot be moved.</summary>
    public static string Digest(SecretPromptDisplay display)
    {
        var text = string.Concat(new[] { display.Secret, display.Executable, display.Arguments, display.Host, display.Delivery }.Select(f => f.Length + ":" + f + ";"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static string Clean(string text)
    {
        var builder = new StringBuilder(Math.Min(text.Length, MaxFieldChars + 1));
        foreach (var c in text)
        {
            if (IsDirectionControl(c))
                continue;

            builder.Append(char.IsControl(c) ? '·' : c);
            if (builder.Length >= MaxFieldChars)
                break;
        }

        var cleaned = builder.ToString();
        return text.Count(c => !IsDirectionControl(c)) > MaxFieldChars ? cleaned + "…" : cleaned;
    }

    // U+202A..U+202E (embeddings and overrides), U+2066..U+2069 (isolates), U+200E and U+200F (marks): they can reorder displayed text.
    private static bool IsDirectionControl(char c) => (int)c is >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069 or 0x200E or 0x200F;
}

/// <summary>The JSON lines of the secret prompt pipe. A line that does not read back is refused (decodes to null).</summary>
public static class SecretPromptWire
{
    public const string PipeNamePrefix = "AiDevHelpers.SecretPrompt.";

    public static string PipeNameForCurrentUser() => PipeNamePrefix + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

    public static string Encode(SecretPromptRequest request) => JsonSerializer.Serialize(new
    {
        kind = "secret-prompt",
        nonce = request.Nonce,
        secret = request.Display.Secret,
        executable = request.Display.Executable,
        arguments = request.Display.Arguments,
        host = request.Display.Host,
        delivery = request.Display.Delivery,
        expiresUtc = request.ExpiresUtc,
    });

    public static string Encode(SecretPromptReply reply) => JsonSerializer.Serialize(new { kind = "secret-prompt-reply", nonce = reply.Nonce, digest = reply.Digest, approved = reply.Approved });

    public static SecretPromptRequest? DecodeRequest(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("kind").GetString() != "secret-prompt")
                return null;

            return new SecretPromptRequest(
                root.GetProperty("nonce").GetString() ?? string.Empty,
                new SecretPromptDisplay(
                    root.GetProperty("secret").GetString() ?? string.Empty,
                    root.GetProperty("executable").GetString() ?? string.Empty,
                    root.GetProperty("arguments").GetString() ?? string.Empty,
                    root.GetProperty("host").GetString() ?? string.Empty,
                    root.GetProperty("delivery").GetString() ?? string.Empty),
                root.GetProperty("expiresUtc").GetDateTime());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    public static SecretPromptReply? DecodeReply(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("kind").GetString() != "secret-prompt-reply")
                return null;

            return new SecretPromptReply(
                root.GetProperty("nonce").GetString() ?? string.Empty,
                root.GetProperty("digest").GetString() ?? string.Empty,
                root.GetProperty("approved").GetBoolean());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>
/// The broker's side of the prompt: asks the tray whether to allow one secret use. Use <see cref="Ask"/> as the runner's ask callback.
/// No tray, no answer, a wrong nonce or digest, a malformed reply, a timeout and "no" are all a denial.
/// </summary>
public sealed class SecretPromptAsker(string pipeName, TimeSpan timeout, string? expectedServerImage = null)
{
    public bool Ask(SecretUseRequest request)
    {
        try
        {
            return AskAsync(request).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or TimeoutException)
        {
            return false;
        }
    }

    private async Task<bool> AskAsync(SecretUseRequest request)
    {
        using var limit = new CancellationTokenSource(timeout);
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(limit.Token).ConfigureAwait(false);
        // Another process of this user could hold the name and answer its own request.
        if (expectedServerImage is not null && !SecretsPipe.IsServer(pipe, expectedServerImage))
            return false;

        var display = SecretPromptText.Display(request);
        var asked = new SecretPromptRequest(Guid.NewGuid().ToString("N"), display, DateTime.UtcNow + timeout);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        await writer.WriteLineAsync(SecretPromptWire.Encode(asked)).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(limit.Token).ConfigureAwait(false);
        var reply = line is null ? null : SecretPromptWire.DecodeReply(line);
        return reply is { Approved: true }
            && string.Equals(reply.Nonce, asked.Nonce, StringComparison.Ordinal)
            && string.Equals(reply.Digest, SecretPromptText.Digest(display), StringComparison.Ordinal);
    }
}
