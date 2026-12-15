using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>server_control_status reports the build and process that answered, so a stale server is visible.</summary>
public sealed class ServerBuildStatusTests
{
    [Fact]
    public void Status_ReportsTheRunningBuildVersionProcessAndStart()
    {
        var root = JsonDocument.Parse(ServerControlTools.ServerControlStatus()).RootElement;

        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("version").GetString()));
        Assert.Equal(Environment.ProcessId, root.GetProperty("pid").GetInt32());
        Assert.True(root.TryGetProperty("started_utc", out _));
    }
}
