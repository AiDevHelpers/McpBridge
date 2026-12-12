using System.Net;
using AiDevHelpers.Helpers.ModelServerHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ModelServerHelper.Tests;

public sealed class OllamaHealthMonitorTests
{
    private static OllamaEndpoint Main => new("main", "http://main:11434", true);

    [Fact]
    public async Task A_probe_records_the_models_of_a_healthy_endpoint()
    {
        using var http = new HttpClient(new FakeHandler(_ => Task.FromResult(FakeHandler.Json("{\"models\":[{\"name\":\"llama3\"}]}"))));
        var monitor = new OllamaHealthMonitor(http);
        monitor.Configure([Main], OllamaSelectStrategy.Failover);

        await monitor.ProbeOnceAsync();

        var status = Assert.Single(monitor.Snapshot());
        Assert.True(status.Healthy);
        Assert.Equal(["llama3"], status.Models);
    }

    [Fact]
    public async Task A_failed_probe_marks_the_endpoint_unhealthy_and_backs_off()
    {
        using var http = new HttpClient(new FakeHandler(_ => Task.FromResult(FakeHandler.Json("{}", HttpStatusCode.InternalServerError))));
        var monitor = new OllamaHealthMonitor(http);
        monitor.Configure([Main], OllamaSelectStrategy.Failover);

        await monitor.ProbeOnceAsync();

        var status = Assert.Single(monitor.Snapshot());
        Assert.False(status.Healthy);
        Assert.NotNull(status.NextRetryAt);
    }

    [Fact]
    public async Task Configuring_the_same_endpoints_keeps_their_health()
    {
        using var http = new HttpClient(new FakeHandler(_ => Task.FromResult(FakeHandler.Json("{}", HttpStatusCode.InternalServerError))));
        var monitor = new OllamaHealthMonitor(http);
        monitor.Configure([Main], OllamaSelectStrategy.Failover);
        await monitor.ProbeOnceAsync();

        monitor.Configure([Main], OllamaSelectStrategy.Failover);

        Assert.False(Assert.Single(monitor.Snapshot()).Healthy);
    }

    [Fact]
    public async Task Changing_the_endpoint_list_starts_fresh()
    {
        using var http = new HttpClient(new FakeHandler(_ => Task.FromResult(FakeHandler.Json("{}", HttpStatusCode.InternalServerError))));
        var monitor = new OllamaHealthMonitor(http);
        monitor.Configure([Main], OllamaSelectStrategy.Failover);
        await monitor.ProbeOnceAsync();

        monitor.Configure([Main with { Url = "http://other:11434" }], OllamaSelectStrategy.Failover);

        var status = Assert.Single(monitor.Snapshot());
        Assert.True(status.Healthy);
        Assert.Equal("http://other:11434", status.Url);
    }
}
