using System.Text.Json.Serialization;

namespace AiDevHelpers.MCP.Http;

/// <summary>RFC 9728 protected-resource metadata served at /.well-known/oauth-protected-resource.</summary>
public sealed record ProtectedResourceMetadata(
    [property: JsonPropertyName("resource")] string Resource,
    [property: JsonPropertyName("authorization_servers")] IReadOnlyList<string> AuthorizationServers,
    [property: JsonPropertyName("bearer_methods_supported")] IReadOnlyList<string> BearerMethodsSupported);

/// <summary>RFC 8414 authorization-server metadata served at /.well-known/oauth-authorization-server.</summary>
public sealed record AuthorizationServerMetadata(
    [property: JsonPropertyName("issuer")] string Issuer,
    [property: JsonPropertyName("authorization_endpoint")] string AuthorizationEndpoint,
    [property: JsonPropertyName("token_endpoint")] string TokenEndpoint,
    [property: JsonPropertyName("registration_endpoint")] string RegistrationEndpoint,
    [property: JsonPropertyName("response_types_supported")] IReadOnlyList<string> ResponseTypesSupported,
    [property: JsonPropertyName("grant_types_supported")] IReadOnlyList<string> GrantTypesSupported,
    [property: JsonPropertyName("code_challenge_methods_supported")] IReadOnlyList<string> CodeChallengeMethodsSupported,
    [property: JsonPropertyName("token_endpoint_auth_methods_supported")] IReadOnlyList<string> TokenEndpointAuthMethodsSupported,
    [property: JsonPropertyName("client_id_metadata_document_supported")] bool ClientIdMetadataDocumentSupported);

/// <summary>Builds the discovery documents. Every URL is derived from one base URL, the origin the client used.</summary>
public static class AuthMetadata
{
    private const string McpPath = "/mcp";

    /// <summary>
    /// Builds the origin (scheme://host[:port]) from the request's scheme and Host header, byte for byte.
    /// Only 127.0.0.1 and localhost are accepted, with no path, userinfo or case change. Returns false otherwise.
    /// </summary>
    public static bool TryBuildBaseUrl(string scheme, string hostHeader, out string baseUrl)
    {
        baseUrl = "";
        if (scheme is not ("http" or "https") || string.IsNullOrEmpty(hostHeader))
        {
            return false;
        }

        if (!Uri.TryCreate($"{scheme}://{hostHeader}", UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Host is not ("127.0.0.1" or "localhost") || uri.Authority != hostHeader || uri.PathAndQuery != "/")
        {
            return false;
        }

        baseUrl = $"{scheme}://{hostHeader}";
        return true;
    }

    public static ProtectedResourceMetadata ProtectedResource(string baseUrl) =>
        new(baseUrl + McpPath, new[] { baseUrl }, new[] { "header" });

    public static AuthorizationServerMetadata AuthorizationServer(string baseUrl) =>
        new(
            Issuer: baseUrl,
            AuthorizationEndpoint: baseUrl + "/authorize",
            TokenEndpoint: baseUrl + "/token",
            RegistrationEndpoint: baseUrl + "/register",
            ResponseTypesSupported: new[] { "code" },
            GrantTypesSupported: new[] { "authorization_code", "refresh_token" },
            CodeChallengeMethodsSupported: new[] { "S256" },
            TokenEndpointAuthMethodsSupported: new[] { "none" },
            ClientIdMetadataDocumentSupported: false);
}
