using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>Only pids this server never started are used, so nothing real is killed.</summary>
public sealed class ManagedProcessToolsTests
{
    [Fact]
    public void Process_list_returns_count_and_array()
    {
        using JsonDocument doc = JsonDocument.Parse(ManagedProcessTools.ProcessList());

        Assert.True(doc.RootElement.TryGetProperty("count", out JsonElement count));
        Assert.True(count.GetInt32() >= 0);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("processes").ValueKind);
    }

    [Fact]
    public void Process_kill_refuses_a_pid_the_server_did_not_start()
    {
        using JsonDocument doc = JsonDocument.Parse(ManagedProcessTools.ProcessKill(int.MaxValue));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("message").GetString()));
    }
}

