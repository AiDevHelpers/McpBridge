using System.Net;
using Xunit;

namespace AiDevHelpers.Helpers.ModelServerHelper.Tests;

public sealed class OllamaEndpointRegistryTests
{
    private static readonly OllamaEndpoint Primary = new("main", "http://main:11434", true);
    private static readonly OllamaEndpoint Backup = new("spare", "http://spare:11434", false);

    private DateTimeOffset _now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private OllamaEndpointRegistry Build(OllamaSelectStrategy strategy, params OllamaEndpoint[] endpoints) =>
        new(endpoints, strategy, () => _now);

    [Fact]
    public void Failover_picks_the_primary_while_it_is_healthy()
    {
        var registry = Build(OllamaSelectStrategy.Failover, Primary, Backup);

        Assert.Equal("main", registry.Select()!.Name);
    }

    [Fact]
    public void Failover_moves_to_the_other_endpoint_and_returns_to_the_primary_after_a_healthy_probe()
    {
        var registry = Build(OllamaSelectStrategy.Failover, Primary, Backup);

        registry.RecordFailure("main");
        Assert.Equal("spare", registry.Select()!.Name);

        // Backoff elapsing alone does not mark the primary healthy; a probe or a success does.
        _now = _now.AddSeconds(3);
        Assert.Equal("spare", registry.Select()!.Name);

        registry.RecordProbe("main", true, null);
        Assert.Equal("main", registry.Select()!.Name);
    }

    [Fact]
    public void Backoff_doubles_per_failure_and_is_capped_at_five_minutes()
    {
        var registry = Build(OllamaSelectStrategy.Failover, Primary);
        var delays = new List<double>();

        for (var i = 0; i < 10; i++)
        {
            registry.RecordFailure("main");
            var status = registry.All().Single();
            delays.Add((status.NextRetryAt!.Value - _now).TotalSeconds);
        }

        Assert.Equal(new double[] { 2, 4, 8, 16, 32, 64, 128, 256, 300, 300 }, delays);
    }

    [Fact]
    public void A_success_clears_the_backoff()
    {
        var registry = Build(OllamaSelectStrategy.Failover, Primary);
        registry.RecordFailure("main");

        registry.RecordSuccess("main");

        var status = registry.All().Single();
        Assert.True(status.Healthy);
        Assert.Null(status.NextRetryAt);
        Assert.Equal(1, status.SuccessCount);
    }

    [Fact]
    public void Round_robin_alternates_between_healthy_endpoints()
    {
        var registry = Build(OllamaSelectStrategy.RoundRobin, Primary, Backup);

        var picks = Enumerable.Range(0, 4).Select(_ => registry.Select()!.Name).ToArray();

        Assert.Equal(new[] { "main", "spare", "main", "spare" }, picks);
    }

    [Fact]
    public void Round_robin_skips_an_endpoint_in_backoff()
    {
        var registry = Build(OllamaSelectStrategy.RoundRobin, Primary, Backup);
        registry.RecordFailure("spare");

        var picks = Enumerable.Range(0, 3).Select(_ => registry.Select()!.Name).ToArray();

        Assert.Equal(new[] { "main", "main", "main" }, picks);
    }

    [Fact]
    public void Explicit_uses_the_named_endpoint_when_healthy()
    {
        var registry = Build(OllamaSelectStrategy.Explicit, Primary, Backup);

        Assert.Equal("spare", registry.Select("spare")!.Name);
    }

    [Fact]
    public void Explicit_falls_back_to_the_primary_when_the_named_endpoint_is_unhealthy()
    {
        var registry = Build(OllamaSelectStrategy.Explicit, Primary, Backup);
        registry.RecordFailure("spare");

        Assert.Equal("main", registry.Select("spare")!.Name);
    }

    [Fact]
    public void Explicit_with_an_unknown_name_uses_the_primary()
    {
        var registry = Build(OllamaSelectStrategy.Explicit, Primary, Backup);

        Assert.Equal("main", registry.Select("nope")!.Name);
    }

    [Fact]
    public void The_first_endpoint_is_primary_when_none_is_flagged()
    {
        var registry = Build(OllamaSelectStrategy.Explicit, new OllamaEndpoint("a", "http://a", false), new OllamaEndpoint("b", "http://b", false));

        var flagged = registry.All().Where(e => e.Primary).Select(e => e.Name).ToArray();

        Assert.Equal(new[] { "a" }, flagged);
    }

    [Fact]
    public void An_empty_registry_selects_nothing()
    {
        var registry = Build(OllamaSelectStrategy.Failover);

        Assert.Null(registry.Select());
    }

    [Fact]
    public void A_healthy_probe_stores_the_models()
    {
        var registry = Build(OllamaSelectStrategy.Failover, Primary);

        registry.RecordProbe("main", true, new[] { "llama3", "qwen" });

        var status = registry.All().Single();
        Assert.True(status.Healthy);
        Assert.Equal(new[] { "llama3", "qwen" }, status.Models);
        Assert.Equal(_now, status.LastCheckedAt);
    }

    [Fact]
    public void A_failed_probe_marks_the_endpoint_unhealthy_and_backs_off()
    {
        var registry = Build(OllamaSelectStrategy.Failover, Primary, Backup);

        registry.RecordProbe("main", false, null);

        var status = registry.All().Single(e => e.Name == "main");
        Assert.False(status.Healthy);
        Assert.NotNull(status.NextRetryAt);
        Assert.Equal("spare", registry.Select()!.Name);
    }

    [Fact]
    public async Task Probe_reads_the_model_names_from_api_tags()
    {
        var handler = new FakeHandler(_ => Task.FromResult(FakeHandler.Json("{\"models\":[{\"name\":\"llama3:latest\"},{\"name\":\"qwen:7b\"}]}")));
        using var http = new HttpClient(handler);

        var result = await OllamaEndpointRegistry.ProbeAsync(http, "http://main:11434/");

        Assert.True(result.Ok);
        Assert.Equal(new[] { "llama3:latest", "qwen:7b" }, result.Models);
        Assert.Equal(new[] { "/api/tags" }, handler.Paths);
    }

    [Fact]
    public async Task Probe_reports_an_error_status_without_throwing()
    {
        var handler = new FakeHandler(_ => Task.FromResult(FakeHandler.Json("{}", HttpStatusCode.InternalServerError)));
        using var http = new HttpClient(handler);

        var result = await OllamaEndpointRegistry.ProbeAsync(http, "http://main:11434");

        Assert.False(result.Ok);
        Assert.Empty(result.Models);
        Assert.Contains("500", result.Error);
    }

    [Fact]
    public async Task Probe_reports_a_connection_failure_without_throwing()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("refused"));
        using var http = new HttpClient(handler);

        var result = await OllamaEndpointRegistry.ProbeAsync(http, "http://down:11434");

        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
    }
}
