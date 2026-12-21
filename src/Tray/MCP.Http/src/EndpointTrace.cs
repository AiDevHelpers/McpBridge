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

    /// <summary>Appends a rejected registration to endpoint.log with what it asked for. Tracing never fails a request.</summary>
    public static void WriteRegistrationRejected(string folder, int status, string body)
    {
        try
        {
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} POST /register rejected -> {status}{RegistrationDetail(body)}";
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "endpoint.log"), line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tracing must never fail a request.
        }
    }

    /// <summary>What a registration body asked for: the client name and redirect URIs. No secret is in the body.</summary>
    public static string RegistrationDetail(string body)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            var name = root.GetProperty("client_name").GetString();
            var uris = root.GetProperty("redirect_uris").EnumerateArray().Select(e => e.GetString() ?? "");
            return $" client_name={name} redirect_uris=[{string.Join(", ", uris)}]";
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return " body=unreadable";
        }
    }

    // The error a redirect carries. The code and state it may also carry are not written.
    private static string? ErrorOf(string location) =>
        Uri.TryCreate(location, UriKind.Absolute, out var uri)
            ? QueryHelpers.ParseQuery(uri.Query).TryGetValue("error", out var error) ? error.ToString() : null
            : null;
}
