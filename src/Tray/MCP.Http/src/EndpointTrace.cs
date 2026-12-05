using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace AiDevHelpers.MCP.Http;

/// <summary>
/// A plain-text trace of the sign-in and MCP requests in endpoint.log: time, method, path and status. For /authorize it adds the
/// client id, the redirect, the resource and the error the request was answered with. Tokens, codes and verifiers are never written.
/// Tracing never fails a request.
/// </summary>
public static class EndpointTrace
{
    public static void Write(string folder, HttpContext context)
    {
        try
        {
            var path = context.Request.Path.Value ?? "/";
            var detail = path == "/authorize" ? AuthorizeDetail(context) : string.Empty;
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {context.Request.Method} {path} -> {context.Response.StatusCode}{detail}";
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "endpoint.log"), line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tracing must never fail a request.
        }
    }

    private static string AuthorizeDetail(HttpContext context)
    {
        var query = context.Request.Query;
        var error = ErrorOf(context.Response.Headers.Location.ToString());
        return $" client_id={query["client_id"]} redirect_uri={query["redirect_uri"]} resource={query["resource"]} error={error ?? "none"}";
    }

    // The error a redirect carries. The code and state it may also carry are not written.
    private static string? ErrorOf(string location) =>
        Uri.TryCreate(location, UriKind.Absolute, out var uri)
            ? QueryHelpers.ParseQuery(uri.Query).TryGetValue("error", out var error) ? error.ToString() : null
            : null;
}
