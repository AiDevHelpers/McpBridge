using System.Text.Json;

namespace AiDevHelpers.MCP.Shim;

/// <summary>
/// Reads the client's stdin lines and forwards each one. The handshake (initialize and notifications/initialized) is forwarded inline,
/// so nothing overtakes it; every other line runs as its own task, so a cancel, a ping or a second call is not stuck behind a running call.
/// Replies are written one at a time. A call that fails with an unexpected error gets a JSON-RPC error for its id.
/// </summary>
public static class StdioPump
{
    public static async Task RunAsync(TextReader input, Func<string, Func<string, Task>, Task> forward, Func<string, Task> write, CancellationToken ct)
    {
        var gate = new SemaphoreSlim(1, 1);
        async Task WriteOne(string reply)
        {
            await gate.WaitAsync(ct);
            try
            {
                await write(reply);
            }
            finally
            {
                gate.Release();
            }
        }

        var running = new List<Task>();
        string? line;
        while ((line = await input.ReadLineAsync(ct)) is not null)
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }

            if (IsHandshake(line))
            {
                await DispatchAsync(line, forward, WriteOne);
                continue;
            }

            running.RemoveAll(t => t.IsCompleted);
            running.Add(DispatchAsync(line, forward, WriteOne));
        }

        await Task.WhenAll(running);
    }

    private static async Task DispatchAsync(string line, Func<string, Func<string, Task>, Task> forward, Func<string, Task> write)
    {
        try
        {
            await forward(line, write);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var id = IdOf(line);
            if (id is not null)
            {
                await write($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"error\":{{\"code\":-32000,\"message\":{JsonSerializer.Serialize(ex.Message)}}}}}");
            }
        }
    }

    private static bool IsHandshake(string line)
    {
        var method = MethodOf(line);
        return method is "initialize" or "notifications/initialized";
    }

    private static string? MethodOf(string line) => Read(line, root => root.TryGetProperty("method", out var m) ? m.GetString() : null);

    private static string? IdOf(string line) => Read(line, root => root.TryGetProperty("id", out var id) ? id.GetRawText() : null);

    private static T? Read<T>(string line, Func<JsonElement, T?> pick)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return pick(doc.RootElement);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
