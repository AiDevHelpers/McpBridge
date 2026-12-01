namespace AiDevHelpers.MCP.Http;

/// <summary>What the gate needs from one request. Pure, so the tests run the gate without a server.</summary>
public sealed record GateRequest(string Scheme, string HostHeader, string Path, string? Origin, string? Authorization);

/// <summary>The gate's answer. A null Status lets the request through; Grant is set when a valid bearer token was presented.</summary>
public sealed record GateDecision(int? Status, string? WwwAuthenticate, GrantInfo? Grant);

/// <summary>
/// Request gate, in the order the plan requires: Host check, then Origin check, then the bearer check on /mcp.
/// /healthz, /.well-known/*, /register, /authorize and /token are not bearer-gated.
/// </summary>
public static class McpGate
{
    private const string McpPath = "/mcp";
    private const string Bearer = "Bearer ";

    /// <summary>
    /// <paramref name="requireBearer"/> false (the Http:RequireAuth setting, localhost only) skips the bearer check on /mcp. The Host and
    /// Origin checks always run.
    /// </summary>
    public static GateDecision Check(GateRequest request, ClientTokenStore store, bool requireBearer = true)
    {
        var host = Uri.TryCreate("http://" + request.HostHeader, UriKind.Absolute, out var parsed) ? parsed.Host : "";
        if (!HttpGuard.HostAllowed(host))
        {
            return Refuse(421);
        }

        if (request.Origin is not null && !HttpGuard.OriginAllowed(request.Origin))
        {
            return Refuse(403);
        }

        if (!requireBearer || !IsBearerGated(request.Path))
        {
            return new GateDecision(null, null, null);
        }

        if (!AuthMetadata.TryBuildBaseUrl(request.Scheme, request.HostHeader, out var baseUrl))
        {
            return Refuse(421);
        }

        var token = BearerToken(request.Authorization);
        if (token is not null && store.TryVerifyAccess(token, out var grant))
        {
            return new GateDecision(null, null, grant);
        }

        return new GateDecision(
            401,
            $"Bearer resource_metadata=\"{baseUrl}/.well-known/oauth-protected-resource\", scope=\"mcp\"",
            null);
    }

    private static bool IsBearerGated(string path) =>
        path == McpPath || path.StartsWith(McpPath + "/", StringComparison.Ordinal);

    private static string? BearerToken(string? header)
    {
        if (header is null || !header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header[Bearer.Length..].Trim();
        return token.Length == 0 ? null : token;
    }

    private static GateDecision Refuse(int status) => new(status, null, null);
}
