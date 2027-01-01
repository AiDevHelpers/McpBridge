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
public sealed class McpRelay(HttpClient http, Uri endpoint, ITokenSource tokens, string? chatSession = null, string? chatFolder = null)
{
    private static readonly string[] NoLines = Array.Empty<string>();

    public string? SessionId { get; private set; }

    /// <summary>The calling client's name, from the initialize request it sent (clientInfo.name).</summary>
    public string? CallerName { get; private set; }

    /// <summary>The timer owner key: a hash of the working folder and the client name. Null until the client names itself.</summary>
    public string? OwnerKey { get; private set; }

    /// <summary>A stable key for one folder and client name, so a reopened upstream session keeps the same owner. Hashed: a path with non-ASCII characters stays out of the header and the log.</summary>
    public static string OwnerKeyFor(string folder, string clientName)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{folder.ToLowerInvariant()}|{clientName}"));
        return Convert.ToHexString(bytes, 0, 16).ToLowerInvariant();
    }

    private string? _initializeLine;
    private string? _initializedLine;

    // One recovery at a time: a 401 approves once, a 404 reopens once, and calls that saw the same failure share the result.
    private readonly SemaphoreSlim _recovery = new(1, 1);
    private int _authGeneration;
    private int _refusals;

    // Ids the client has cancelled. A cancelled call that was waiting on an approval or a reopen is not sent again.
    private readonly HashSet<string> _cancelled = new(StringComparer.Ordinal);

    /// <summary>Relays one line and hands each reply line to emit. Event-stream replies are emitted as they arrive, so progress notices reach the client during the call.</summary>
    public async Task ForwardAsync(string line, Func<string, Task> emit, CancellationToken ct)
    {
        foreach (var reply in await ForwardCoreAsync(line, emit, ct))
        {
            await emit(reply);
        }
    }

    /// <summary>Relays one line and returns the reply lines once the call is complete.</summary>
    public async Task<IReadOnlyList<string>> ForwardAsync(string line, CancellationToken ct)
    {
        var lines = new List<string>();
        await ForwardAsync(line, reply => { lines.Add(reply); return Task.CompletedTask; }, ct);
        return lines;
    }

    private async Task<IReadOnlyList<string>> ForwardCoreAsync(string line, Func<string, Task> emit, CancellationToken ct)
    {
        var id = RequestId(line);
        RememberCancel(line);
        var named = ReadCallerName(line);
        if (named is not null && CallerName is null)
        {
            CallerName = named;
            OwnerKey = OwnerKeyFor(Environment.CurrentDirectory, named);
            tokens.UseCaller(named);
        }

        RememberHandshake(line);
        try
        {
            var sessionAtSend = SessionId;
            var authAtSend = _authGeneration;
            var refusalsAtSend = _refusals;
            using var first = await SendAsync(line, ct, sessionAtSend);
            if (first.StatusCode == HttpStatusCode.NotFound && sessionAtSend is not null && await ReopenOnceAsync(sessionAtSend, ct))
            {
                if (IsCancelled(id))
                {
                    return NoLines;
                }

                using var again = await SendAsync(line, ct, SessionId);
                return await ReadAsync(again, id, emit, ct);
            }

            if (first.StatusCode != HttpStatusCode.Unauthorized)
            {
                return await ReadAsync(first, id, emit, ct);
            }

            if (CallerName is null)
            {
                // No client name yet: approving now would store and show an unnamed "AI client".
                return ErrorFor(id, "The AiDevHelpers shim has no client name yet. Send initialize first.");
            }

            if (!await ReauthorizeOnceAsync(authAtSend, refusalsAtSend, ct))
            {
                return ErrorFor(id, "The AiDevHelpers server did not approve this shim. Allow it in the tray and try again.");
            }

            if (IsCancelled(id))
            {
                return NoLines;
            }

            using var second = await SendAsync(line, ct, SessionId);
            return second.StatusCode == HttpStatusCode.Unauthorized
                ? ErrorFor(id, "The AiDevHelpers server did not approve this shim. Allow it in the tray and try again.")
                : await ReadAsync(second, id, emit, ct);
        }
        catch (HttpRequestException)
        {
            return ErrorFor(id, "The AiDevHelpers server is not running.");
        }
    }

    private void RememberCancel(string line)
    {
        if (ReadMethod(line) != "notifications/cancelled")
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.TryGetProperty("params", out var parameters) && parameters.TryGetProperty("requestId", out var requestId))
            {
                lock (_cancelled)
                {
                    _cancelled.Add(requestId.GetRawText());
                }
            }
        }
        catch (JsonException)
        {
            // Not a cancel we can read; the server gets the line as it is.
        }
    }

    private bool IsCancelled(string? id)
    {
        if (id is null)
        {
            return false;
        }

        lock (_cancelled)
        {
            return _cancelled.Contains(id);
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

        // The old id stays published until the new one is ready, so other calls keep their session; a failed reopen keeps it too.
        string? fresh;
        using (var initialize = await SendAsync(_initializeLine, ct, null))
        {
            if (!initialize.IsSuccessStatusCode || !initialize.Headers.TryGetValues("Mcp-Session-Id", out var ids))
            {
                return false;
            }

            fresh = ids.First();
        }

        if (_initializedLine is not null)
        {
            using (await SendAsync(_initializedLine, ct, fresh))
            {
            }
        }

        SessionId = fresh;
        return true;
    }

    /// <summary>Reopens the session once for every call that saw the same stale id; a call that finds it already replaced just resends.</summary>
    private async Task<bool> ReopenOnceAsync(string staleSession, CancellationToken ct)
    {
        await _recovery.WaitAsync(ct);
        try
        {
            return SessionId != staleSession || await ReopenSessionAsync(ct);
        }
        finally
        {
            _recovery.Release();
        }
    }

    /// <summary>Approves once for every call that saw the same 401; a call that saw an approval refused does not prompt again.</summary>
    private async Task<bool> ReauthorizeOnceAsync(int authAtSend, int refusalsAtSend, CancellationToken ct)
    {
        await _recovery.WaitAsync(ct);
        try
        {
            if (_authGeneration != authAtSend)
            {
                return true;
            }

            if (_refusals != refusalsAtSend)
            {
                return false;
            }

            if (await tokens.ReauthorizeAsync(CallerName, ct))
            {
                _authGeneration++;
                return true;
            }

            _refusals++;
            return false;
        }
        finally
        {
            _recovery.Release();
        }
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

    /// <summary>Tells the server this client is gone. Best effort: an unreachable server drops the session when it idles.</summary>
    public async Task EndSessionAsync(CancellationToken ct)
    {
        if (SessionId is null)
        {
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, endpoint);
            request.Headers.Add("Mcp-Session-Id", SessionId);
            if (await tokens.AccessTokenAsync(ct) is { } token)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // The client is closing; there is no one left to tell.
        }
    }

    private Task<HttpResponseMessage> SendAsync(string line, CancellationToken ct) => SendAsync(line, ct, SessionId);

    private async Task<HttpResponseMessage> SendAsync(string line, CancellationToken ct, string? session)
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

        if (session is not null)
        {
            request.Headers.Add("Mcp-Session-Id", session);
        }

        if (OwnerKey is not null)
        {
            request.Headers.Add("X-Timer-Owner", OwnerKey);
        }

        // Which chat this shim serves, so the shared server can say who is calling. The folder is base64: a header holds ASCII only.
        if (chatSession is not null)
        {
            request.Headers.Add("X-AiDev-Chat", chatSession);
        }

        // Sent without a chat id too: the server indexes what the folders of working chats hold.
        if (chatFolder is not null)
        {
            request.Headers.Add("X-AiDev-Folder", Convert.ToBase64String(Encoding.UTF8.GetBytes(chatFolder)));
        }

        // Headers first: the event stream is read as it arrives, not after the whole call has finished.
        return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private async Task<IReadOnlyList<string>> ReadAsync(HttpResponseMessage response, string? id, Func<string, Task> emit, CancellationToken ct)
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

        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var answered = false;
            try
            {
                await ReadEventsAsync(reader, line =>
                {
                    // A reply carries the request's id and no method; progress notices and server requests do not count.
                    answered |= id is not null && RequestId(line) == id && ReadMethod(line) is null;
                    return emit(line);
                }, ct);
            }
            catch (IOException)
            {
                // The service stopped or restarted mid-call. The shim stays up: the next request reopens the session.
                return answered ? NoLines : ErrorFor(id, "The connection to the AiDevHelpers server was lost before it answered. The call may or may not have run.");
            }

            return NoLines;
        }

        var body = await response.Content.ReadAsStringAsync(ct);

        return string.IsNullOrWhiteSpace(body) ? NoLines : new[] { body.Trim() };
    }

    /// <summary>
    /// Emits the data of each server-sent event as it is read, one line per event. Other fields (event, id, comments) are dropped.
    /// Each event is emitted when its blank line arrives, so a progress notice does not wait for the final reply.
    /// </summary>
    private static async Task ReadEventsAsync(TextReader reader, Func<string, Task> emit, CancellationToken ct)
    {
        var data = new StringBuilder();
        string? raw;
        while ((raw = await reader.ReadLineAsync(ct)) is not null)
        {
            if (raw.Length == 0)
            {
                await FlushAsync(data, emit);
            }
            else if (raw.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0)
                {
                    data.Append('\n');
                }

                data.Append(raw.AsSpan(5).TrimStart(' ').ToString());
            }
        }

        await FlushAsync(data, emit);
    }

    private static async Task FlushAsync(StringBuilder data, Func<string, Task> emit)
    {
        if (data.Length > 0)
        {
            var line = data.ToString();
            data.Clear();
            await emit(line);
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
