using AiDevHelpers.MCP.Core.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

/// <summary>Two clients on one HTTP server get their own timers: one session never lists or cancels another's.</summary>
public sealed class TimerHttpIsolationTests
{
    private sealed class NullSink : ITimerSink
    {
        public Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct) => Task.CompletedTask;
    }

    private static async Task<string> Call(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments);
        return Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
    }

    private static Task<McpClient> Connect(string address) => McpClient.CreateAsync(new HttpClientTransport(
        new HttpClientTransportOptions { Endpoint = new Uri(address + "/mcp"), TransportMode = HttpTransportMode.StreamableHttp }));

    [Fact(Timeout = 60000)]
    public async Task ASessionOverHttp_DoesNotSeeOrCancelAnotherSessionsTimer()
    {
        var toolType = typeof(TimerRegistry).Assembly.GetType("AiDevHelpers.MCP.Core.Tools.TimerTools", throwOnError: true)!;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new TimerRegistry(TimeProvider.System, new NullSink(), perOwner: 20, total: 200));
        builder.Services.AddMcpServer()
            .WithHttpTransport(options => options.Stateless = false)
            .WithTools([toolType]);
        await using var app = builder.Build();
        app.MapMcp("/mcp");
        await app.StartAsync();
        var address = app.Urls.First();

        await using var first = await Connect(address);
        await using var second = await Connect(address);

        var started = await Call(first, "timer_start", new() { ["id"] = "mine", ["seconds"] = 600, ["message"] = "first only" });
        var otherList = await Call(second, "timer_list", []);
        var otherCancel = await Call(second, "timer_cancel", new() { ["id"] = "mine" });
        var ownList = await Call(first, "timer_list", []);

        Assert.Contains("\"ok\":true", started, StringComparison.Ordinal);
        Assert.DoesNotContain("first only", otherList, StringComparison.Ordinal);
        Assert.Contains("\"ok\":false", otherCancel, StringComparison.Ordinal);
        Assert.Contains("first only", ownList, StringComparison.Ordinal);

        await app.StopAsync();
    }
}
