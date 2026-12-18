using System.Text;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Http;

/// <summary>What an endpoint answers: a status, a JSON body, or a redirect Location. NoStore marks token responses.</summary>
public sealed record EndpointResult(int Status, string? Body = null, string? Location = null, bool NoStore = false);

/// <summary>Redirect URIs a client may register: http on 127.0.0.1 or localhost, with or without a path, and no query or fragment.</summary>
public static class RedirectRules
{
    public static bool IsAllowed(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (IsClaudeAppCallback(parsed))
        {
            return true;
        }

        return parsed.Scheme == "http"
            && (parsed.Host is "127.0.0.1" or "localhost")
            && parsed.Query.Length == 0
            && parsed.Fragment.Length == 0
            && parsed.UserInfo.Length == 0;
    }

    /// <summary>The one custom-scheme callback the Claude app registers: claude://claude.ai/mcp-auth-callback/sdk, exactly.</summary>
    private static bool IsClaudeAppCallback(Uri uri) =>
        uri.Scheme == "claude"
        && uri.Host == "claude.ai"
        && uri.AbsolutePath == "/mcp-auth-callback/sdk"
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0
        && uri.UserInfo.Length == 0;
}

/// <summary>
/// The /register, /authorize and /token logic, without the HTTP plumbing, so the tests run the whole flow in-process. Approval goes through
/// the tray (ClientConnectApprover). Nothing is redirected to a client whose redirect URI is not registered.
/// </summary>
public sealed class OAuthEndpoints(ClientRegistry registry, AuthCodeStore codes, ClientTokenStore tokens, ClientConnectApprover approver)
{
    public const int MaxBodyBytes = 4096;
    public const string FormType = "application/x-www-form-urlencoded";
    public const string JsonType = "application/json";
    private const int MaxRedirectUris = 5;
    private const int MaxNameLength = 100;
    private const int AccessLifetimeSeconds = 3600;

    /// <summary>Reads a request body up to the limit. Returns null when it is longer, so the caller answers 413.</summary>
    public static async Task<string?> ReadLimitedAsync(Stream body, int limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await body.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > limit)
            {
                return null;
            }
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Dynamic client registration: a loopback redirect list, validated before the record is kept.</summary>
    public Task<EndpointResult> RegisterAsync(string? contentType, string body)
    {
        if (!IsType(contentType, JsonType))
        {
            return Task.FromResult(Error(415, "unsupported_media_type"));
        }

        if (Encoding.UTF8.GetByteCount(body) > MaxBodyBytes)
        {
            return Task.FromResult(Error(413, "payload_too_large"));
        }

        string? name;
        string[] uris;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            name = root.GetProperty("client_name").GetString();
            uris = root.GetProperty("redirect_uris").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Task.FromResult(Error(400, "invalid_client_metadata"));
        }

        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength)
        {
            return Task.FromResult(Error(400, "invalid_client_metadata"));
        }

        if (uris.Length == 0 || uris.Length > MaxRedirectUris || !uris.All(RedirectRules.IsAllowed))
        {
            return Task.FromResult(Error(400, "invalid_redirect_uri"));
        }

        // A name that is already registered is replaced: the old record goes and its tokens are revoked. Approval still happens at /authorize.
        var existing = registry.Snapshot().FirstOrDefault(c => string.Equals(c.ClientName, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            registry.Remove(existing.ClientId);
            tokens.RevokeClient(existing.ClientId);
        }

        var client = registry.Register(name, uris);
        if (client is null)
        {
            return Task.FromResult(Error(403, "registration_limit"));
        }

        var json = JsonSerializer.Serialize(new
        {
            client_id = client.ClientId,
            client_name = client.ClientName,
            redirect_uris = client.RedirectUris,
            token_endpoint_auth_method = "none",
        });
        return Task.FromResult(new EndpointResult(201, json));
    }

    /// <summary>
    /// The authorization step. Without a registered client and redirect URI it answers 400 and never redirects. With them, every other
    /// problem and a refusal are redirected back with an error; an approval redirects with a one-time code.
    /// </summary>
    public async Task<EndpointResult> AuthorizeAsync(IReadOnlyDictionary<string, string> query, string baseUrl, CancellationToken ct)
    {
        var client = registry.Find(Get(query, "client_id"));
        var redirect = Get(query, "redirect_uri");
        if (client is null || !client.RedirectUris.Contains(redirect, StringComparer.Ordinal))
        {
            return Error(400, "invalid_request");
        }

        var state = Get(query, "state");
        if (state.Length == 0)
        {
            return ErrorRedirect(redirect, state, "invalid_request");
        }

        if (Get(query, "response_type") != "code")
        {
            return ErrorRedirect(redirect, state, "unsupported_response_type");
        }

        var challenge = Get(query, "code_challenge");
        if (Get(query, "code_challenge_method") != "S256" || challenge.Length == 0)
        {
            return ErrorRedirect(redirect, state, "invalid_request");
        }

        var resource = Get(query, "resource");
        if (resource != baseUrl + "/mcp")
        {
            return ErrorRedirect(redirect, state, "invalid_target");
        }

        var digest = ClientConnectWire.Digest(client.ClientName, redirect, challenge, state, resource);
        // A client marked "always allow" connects without asking; any other client is asked, and may be marked from the answer.
        var decision = client.AlwaysAllowed
            ? new ClientConnectDecision(true)
            : await approver.ApproveDecisionAsync(client.ClientName, redirect, digest, registry.Count, ct);
        if (decision.AlwaysAllow)
        {
            registry.SetAlwaysAllowed(client.ClientId, true);
        }

        if (!decision.Approved)
        {
            return new EndpointResult(302, Location: OAuthRedirects.Denied(redirect, state));
        }

        var code = codes.Issue(client.ClientId, redirect, challenge, "S256", resource);
        if (code is null)
        {
            return ErrorRedirect(redirect, state, "server_error");
        }

        return new EndpointResult(302, Location: Append(redirect, ("code", code), ("state", state)));
    }

    /// <summary>The token step: a one-time code with its PKCE verifier, or a refresh. Token responses are never cached.</summary>
    public EndpointResult Token(string? contentType, string body)
    {
        if (!IsType(contentType, FormType))
        {
            return NoStore(Error(415, "unsupported_media_type"));
        }

        if (Encoding.UTF8.GetByteCount(body) > MaxBodyBytes)
        {
            return NoStore(Error(413, "payload_too_large"));
        }

        var form = ParseForm(body);
        switch (Get(form, "grant_type"))
        {
            case "authorization_code":
                {
                    var grant = codes.Redeem(Get(form, "code"), Get(form, "code_verifier"), Get(form, "client_id"), Get(form, "redirect_uri"), Get(form, "resource"));
                    if (grant is null)
                    {
                        return NoStore(Error(400, "invalid_grant"));
                    }

                    var issued = tokens.Issue(grant.ClientId, grant.Resource);
                    return NoStore(TokenBody(issued));
                }

            case "refresh_token":
                {
                    var issued = tokens.Refresh(Get(form, "refresh_token"));
                    return issued is null ? NoStore(Error(400, "invalid_grant")) : NoStore(TokenBody(issued));
                }

            default:
                return NoStore(Error(400, "unsupported_grant_type"));
        }
    }

    /// <summary>Splits an application/x-www-form-urlencoded body. A repeated key keeps its last value.</summary>
    public static IReadOnlyDictionary<string, string> ParseForm(string body)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = eq < 0 ? pair : pair[..eq];
            var value = eq < 0 ? "" : pair[(eq + 1)..];
            values[Decode(key)] = Decode(value);
        }

        return values;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    private static string Get(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : "";

    private static bool IsType(string? contentType, string expected) =>
        contentType is not null && contentType.StartsWith(expected, StringComparison.OrdinalIgnoreCase);

    private static string TokenBody(IssuedTokens issued) => JsonSerializer.Serialize(new
    {
        access_token = issued.AccessToken,
        token_type = "Bearer",
        expires_in = AccessLifetimeSeconds,
        refresh_token = issued.RefreshToken,
        scope = "mcp",
    });

    private static EndpointResult NoStore(EndpointResult result) => result with { NoStore = true };

    private static EndpointResult NoStore(string body) => new(200, body, NoStore: true);

    private static EndpointResult Error(int status, string error) =>
        new(status, JsonSerializer.Serialize(new { error }));

    private static EndpointResult ErrorRedirect(string redirect, string state, string error) =>
        new(302, Location: Append(redirect, ("error", error), ("state", state)));

    private static string Append(string redirect, params (string Key, string Value)[] pairs)
    {
        var query = string.Join("&", pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        return redirect + (redirect.Contains('?') ? "&" : "?") + query;
    }
}
