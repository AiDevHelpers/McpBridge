using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>The request sent to the tray to approve one client's connection. Digest binds the reply to the exact connect request.</summary>
public sealed record ClientConnectRequest(string Nonce, string ClientName, string RedirectUri, string Digest, DateTime RequestedUtc, DateTime ExpiresUtc);

/// <summary>The tray's answer. It must echo the nonce and digest; Approved is true only for a yes.</summary>
public sealed record ClientConnectReply(string Nonce, string Digest, bool Approved, bool AlwaysAllow = false);

/// <summary>What the person chose on the connection prompt. AlwaysAllow applies to the client only when Approved.</summary>
public sealed record ClientConnectDecision(bool Approved, bool AlwaysAllow = false);

/// <summary>
/// The client-connect wire format on the approval pipe: one JSON line each way, version 2, kind "client-connect" (and
/// "client-connect-reply"). Any other version, kind or shape is refused (decodes to null). The MCP server and the tray both use it.
/// </summary>
public static class ClientConnectWire
{
    public const int Version = 2;
    public const string RequestKind = "client-connect";
    public const string ReplyKind = "client-connect-reply";

    /// <summary>Binds the connect request: a length-prefixed digest of the client name, redirect URI, challenge, state and resource.</summary>
    public static string Digest(string clientName, string redirectUri, string codeChallenge, string state, string resource)
    {
        var fields = new[] { clientName, redirectUri, codeChallenge, state, resource };
        var text = string.Join("\n", fields.Select(f => f.Length + ":" + f));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static string Encode(ClientConnectRequest request) => JsonSerializer.Serialize(new
    {
        v = Version,
        kind = RequestKind,
        nonce = request.Nonce,
        clientName = request.ClientName,
        redirectUri = request.RedirectUri,
        digest = request.Digest,
        requestedUtc = request.RequestedUtc,
        expiresUtc = request.ExpiresUtc,
    });

    public static string Encode(ClientConnectReply reply) => JsonSerializer.Serialize(new
    {
        v = Version,
        kind = ReplyKind,
        nonce = reply.Nonce,
        digest = reply.Digest,
        approved = reply.Approved,
        always = reply.AlwaysAllow,
    });

    public static ClientConnectRequest? DecodeRequest(string line) =>
        Parse(line, RequestKind, root => new ClientConnectRequest(
            root.GetProperty("nonce").GetString() ?? string.Empty,
            root.GetProperty("clientName").GetString() ?? string.Empty,
            root.GetProperty("redirectUri").GetString() ?? string.Empty,
            root.GetProperty("digest").GetString() ?? string.Empty,
            root.GetProperty("requestedUtc").GetDateTime(),
            root.GetProperty("expiresUtc").GetDateTime()));

    public static ClientConnectReply? DecodeReply(string line) =>
        Parse(line, ReplyKind, root => new ClientConnectReply(
            root.GetProperty("nonce").GetString() ?? string.Empty,
            root.GetProperty("digest").GetString() ?? string.Empty,
            root.GetProperty("approved").GetBoolean(),
            root.TryGetProperty("always", out var always) && always.GetBoolean()));

    private static T? Parse<T>(string line, string kind, Func<JsonElement, T> build) where T : class
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("v").GetInt32() != Version || root.GetProperty("kind").GetString() != kind)
            {
                return null;
            }

            return build(root);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
