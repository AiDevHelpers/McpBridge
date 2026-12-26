using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Waits for a Test Explorer result to appear in the IDE output pane. Polls once a second for up to
/// <c>timeoutSeconds</c>. A finished result is returned at once. A run still in progress is returned as it is at the
/// timeout. When nothing has started by then, the reply says so with <c>state: not_started</c>. The clock and delay are
/// injected so tests do not sleep.
/// </summary>
internal static class TestResultWait
{
    public static async Task<string> WaitAsync(Func<Task<string>> read, int timeoutSeconds, Func<TimeSpan, CancellationToken, Task> delay, CancellationToken ct)
    {
        var reply = await read();
        for (var waited = 0; !IsOk(reply) && waited < timeoutSeconds; waited++)
        {
            await delay(TimeSpan.FromSeconds(1), ct);
            reply = await read();
        }

        if (IsOk(reply) || IsRunning(reply))
        {
            return reply;
        }

        return JsonSerializer.Serialize(new { ok = true, state = "not_started", discovered = false });
    }

    private static bool IsOk(string reply) => Flag(reply, "ok") == true;

    private static bool IsRunning(string reply) => Flag(reply, "running") == true;

    private static bool? Flag(string reply, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            return doc.RootElement.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.ValueKind == JsonValueKind.True
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
