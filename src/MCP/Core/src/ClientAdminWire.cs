using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>A registered client as the tray lists it. LastUsedUtc is null until the client has made a request.</summary>
public sealed record ClientSummary(string ClientId, string ClientName, DateTime RegisteredUtc, DateTime? LastUsedUtc);

/// <summary>
/// The client admin pipe: one JSON line per request and per reply, version 1. The tray lists the clients and revokes one; the MCP server
/// holds the state and answers. Anything it cannot read is refused (decodes to null).
/// </summary>
public static class ClientAdminWire
{
    public const int Version = 1;
    public const string ListKind = "clients-list";
    public const string ListReplyKind = "clients-list-reply";
    public const string RevokeKind = "clients-revoke";
    public const string RevokeReplyKind = "clients-revoke-reply";
    public const string PipeNamePrefix = "AiDevHelpers.ClientAdmin.";

    /// <summary>The pipe name for the signed-in user. The MCP server and the tray run as that user.</summary>
    public static string PipeNameForCurrentUser() =>
        PipeNamePrefix + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

    public static string EncodeListRequest() => JsonSerializer.Serialize(new { v = Version, kind = ListKind });

    public static string EncodeRevokeRequest(string clientId) =>
        JsonSerializer.Serialize(new { v = Version, kind = RevokeKind, clientId });

    public static string EncodeListReply(IEnumerable<ClientSummary> clients) => JsonSerializer.Serialize(new
    {
        v = Version,
        kind = ListReplyKind,
        clients = clients.Select(c => new { id = c.ClientId, name = c.ClientName, registeredUtc = c.RegisteredUtc, lastUsedUtc = c.LastUsedUtc }),
    });

    public static string EncodeRevokeReply(bool revoked) => JsonSerializer.Serialize(new { v = Version, kind = RevokeReplyKind, revoked });

    /// <summary>The kind of a request line, or null when it is not a version 1 request this format knows.</summary>
    public static string? KindOf(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("v").GetInt32() != Version)
            {
                return null;
            }

            var kind = root.GetProperty("kind").GetString();
            return kind is ListKind or RevokeKind ? kind : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The client id of a revoke request, or null.</summary>
    public static string? DecodeRevokeRequest(string line) => Read(line, RevokeKind, root => root.GetProperty("clientId").GetString());

    public static IReadOnlyList<ClientSummary>? DecodeListReply(string line) => Read(line, ListReplyKind, root =>
        root.GetProperty("clients").EnumerateArray().Select(c => new ClientSummary(
            c.GetProperty("id").GetString() ?? string.Empty,
            c.GetProperty("name").GetString() ?? string.Empty,
            c.GetProperty("registeredUtc").GetDateTime(),
            c.GetProperty("lastUsedUtc").ValueKind == JsonValueKind.Null ? null : c.GetProperty("lastUsedUtc").GetDateTime())).ToList());

    /// <summary>The answer to a revoke request: true when the client was found and revoked.</summary>
    public static bool DecodeRevokeReply(string line) => Read(line, RevokeReplyKind, root => root.GetProperty("revoked").GetBoolean());

    /// <summary>Reads one line of the given kind. Anything else returns default: null for a reference type, false for a bool (fail closed).</summary>
    private static T? Read<T>(string line, string kind, Func<JsonElement, T> build)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            return root.GetProperty("v").GetInt32() == Version && root.GetProperty("kind").GetString() == kind ? build(root) : default;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return default;
        }
    }
}
