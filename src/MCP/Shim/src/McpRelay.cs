using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AiDevHelpers.MCP.Shim;

/// <summary>Where the relay gets its bearer token. After a 401, ReauthorizeAsync runs the approval again and returns true when a new token is ready.</summary>
public interface ITokenSource
{
    Task<string?> AccessTokenAsync(CancellationToken ct);

    /// <summary>Runs the approval again. callerName is the calling client's name from its initialize request, or null before one.</summary>
    Task<bool> ReauthorizeAsync(string? callerName, CancellationToken ct);

    /// <summary>Tells the source who the caller is, once its initialize request names it. A source with one shared vault ignores it.</summary>
    void UseCaller(string? callerName)
    {
    }
}

/// <summary>
/// Relays one JSON-RPC line to the HTTP MCP server and returns the reply lines. Carries the bearer token and the session id. A 401 runs
/// the approval again once. A request that cannot be answered gets a JSON-RPC error with its own id; a notification gets nothing.
/// </summary>
public sealed class McpRelay(HttpClient http, Uri endpoint, ITokenSource tokens)
{
    private static readonly string[] NoLines = Array.Empty<string>();

    public string? SessionId { get; private set; }

    /// <summary>The calling client's name, from the initialize request it sent (clientInfo.name).</summary>
    public string? CallerName { get; private set; }

    private string? _initializeLine;
    private string? _initializedLine;

    public async Task<IReadOnlyList<string>> ForwardAsync(string line, CancellationToken ct)
    {
        var id = RequestId(line);
        var named = ReadCallerName(line);
        if (named is not null && CallerName is null)
        {
            CallerName = named;
            tokens.UseCaller(named);
        }

        RememberHandshake(line);
        try
        {
            using var first = await SendAsync(line, ct);
            if (first.StatusCode == HttpStatusCode.NotFound && SessionId is not null && await ReopenSessionAsync(ct))
            {
                using var again = await SendAsync(line, ct);
                return await ReadAsync(again, id, ct);
            }

            if (first.StatusCode != HttpStatusCode.Unauthorized)
            {
                return await ReadAsync(first, id, ct);
            }

            if (!await tokens.ReauthorizeAsync(CallerName, ct))
            {
                return ErrorFor(id, "The AiDevHelpers server did not approve this shim. Allow it in the tray and try again.");
            }

            using var second = await SendAsync(line, ct);
            return second.StatusCode == HttpStatusCode.Unauthorized
                ? ErrorFor(id, "The AiDevHelpers server did not approve this shim. Allow it in the tray and try again.")
                : await ReadAsync(second, id, ct);
        }
        catch (HttpRequestException)
        {
            return ErrorFor(id, "The AiDevHelpers server is not running.");
        }
    }

    /// <summary>Keeps the client's initialize and initialized lines, so a new upstream session can be opened after a server restart.</summary>
    private void RememberHandshake(string line)
    {
        switch (ReadMethod(line))
        {
            case "initialize":
                _initializeLine = line;
                break;
            case "notifications/initialized":
                _initializedLine = line;
                break;
        }
    }

    /// <summary>
    /// Opens a new upstream session after the server forgot the old one: replays the client's initialize and initialized lines and
    /// keeps the new session id. Returns false when the initialize is not answered with a session.
    /// </summary>
    private async Task<bool> ReopenSessionAsync(CancellationToken ct)
    {
        if (_initializeLine is null)
        {
            return false;
        }

        SessionId = null;
        using (var initialize = await SendAsync(_initializeLine, ct))
        {
            if (!initialize.IsSuccessStatusCode || !initialize.Headers.TryGetValues("Mcp-Session-Id", out var ids))
            {
                return false;
            }

            SessionId = ids.First();
        }

        if (_initializedLine is not null)
        {
            using (await SendAsync(_initializedLine, ct))
            {
            }
        }

        return true;
    }

    private static string? ReadMethod(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.TryGetProperty("method", out var method) ? method.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string line, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(line, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var token = await tokens.AccessTokenAsync(ct);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (SessionId is not null)
        {
            request.Headers.Add("Mcp-Session-Id", SessionId);
        }

        return await http.SendAsync(request, ct);
    }

    private async Task<IReadOnlyList<string>> ReadAsync(HttpResponseMessage response, string? id, CancellationToken ct)
    {
        if (response.Headers.TryGetValues("Mcp-Session-Id", out var ids))
        {
            SessionId = ids.First();
        }

        if (response.StatusCode == HttpStatusCode.Accepted)
        {
            return NoLines;
        }

        if (!response.IsSuccessStatusCode)
        {
            return ErrorFor(id, $"The AiDevHelpers server answered {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            return EventData(body);
        }

        return string.IsNullOrWhiteSpace(body) ? NoLines : new[] { body.Trim() };
    }

    /// <summary>The data of each server-sent event, one line per event. Other fields (event, id, comments) are dropped.</summary>
    private static IReadOnlyList<string> EventData(string body)
    {
        var lines = new List<string>();
        var data = new StringBuilder();
        foreach (var raw in body.Split('\n'))
        {
            var text = raw.TrimEnd('\r');
            if (text.Length == 0)
            {
                Flush(lines, data);
            }
            else if (text.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0)
                {
                    data.Append('\n');
                }

                data.Append(text.AsSpan(5).TrimStart(' ').ToString());
            }
        }

        Flush(lines, data);
        return lines;
    }

    private static void Flush(List<string> lines, StringBuilder data)
    {
        if (data.Length > 0)
        {
            lines.Add(data.ToString());
            data.Clear();
        }
    }

    /// <summary>The clientInfo.name of an initialize request, or null for any other line.</summary>
    private static string? ReadCallerName(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.TryGetProperty("method", out var method) || method.GetString() != "initialize")
            {
                return null;
            }

            return root.GetProperty("params").GetProperty("clientInfo").GetProperty("name").GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The raw JSON of the request's id, or null for a notification (or a line that is not JSON).</summary>
    private static string? RequestId(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.TryGetProperty("id", out var id) ? id.GetRawText() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> ErrorFor(string? id, string message)
    {
        if (id is null)
        {
            return NoLines;
        }

        return new[]
        {
            $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"error\":{{\"code\":-32000,\"message\":{JsonSerializer.Serialize(message)}}}}}",
        };
    }
}
