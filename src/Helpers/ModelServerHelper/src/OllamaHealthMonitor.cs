namespace AiDevHelpers.Helpers.ModelServerHelper;

/// <summary>
/// Keeps Ollama endpoint health current between calls. <see cref="Configure"/> sets the endpoint list and strategy;
/// an unchanged list keeps the health it has, a changed one starts a new registry. <see cref="ProbeOnceAsync"/> probes
/// every endpoint and records the result, so a failed endpoint backs off and a recovered one is picked up again.
/// </summary>
public sealed class OllamaHealthMonitor(HttpClient http)
{
    private readonly object _gate = new();
    private OllamaEndpointRegistry _registry = new(Array.Empty<OllamaEndpoint>(), OllamaSelectStrategy.Failover);
    private string _signature = string.Empty;

    /// <summary>Sets the endpoints and strategy. Does nothing when they are the same as before.</summary>
    public void Configure(IEnumerable<OllamaEndpoint> endpoints, OllamaSelectStrategy strategy)
    {
        var list = endpoints.ToList();
        var signature = strategy + "|" + string.Join(";", list.Select(e => $"{e.Name}={e.Url}:{e.Primary}"));
        lock (_gate)
        {
            if (signature == _signature)
            {
                return;
            }

            _registry = new OllamaEndpointRegistry(list, strategy);
            _signature = signature;
        }
    }

    /// <summary>The endpoints with their health as of the last probe.</summary>
    public IReadOnlyList<OllamaEndpointStatus> Snapshot()
    {
        lock (_gate)
        {
            return _registry.All();
        }
    }

    /// <summary>Probes every endpoint once and records the result.</summary>
    public async Task ProbeOnceAsync(CancellationToken ct = default)
    {
        OllamaEndpointRegistry registry;
        lock (_gate)
        {
            registry = _registry;
        }

        foreach (var endpoint in registry.All())
        {
            ct.ThrowIfCancellationRequested();
            var probe = await OllamaEndpointRegistry.ProbeAsync(http, endpoint.Url, ct).ConfigureAwait(false);
            registry.RecordProbe(endpoint.Name, probe.Ok, probe.Ok ? probe.Models : null);
        }
    }
}
