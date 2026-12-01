using System.Net.Http;
using System.Text.Json;

namespace AiDevHelpers.Helpers.ModelServerHelper;

/// <summary>How a call picks among the Ollama endpoints.</summary>
public enum OllamaSelectStrategy
{
    /// <summary>The primary endpoint while it is healthy; otherwise the first healthy one.</summary>
    Failover,

    /// <summary>Each call takes the next healthy endpoint in turn.</summary>
    RoundRobin,

    /// <summary>The named endpoint when it is healthy; otherwise the primary.</summary>
    Explicit,
}

/// <summary>One configured Ollama endpoint (name, base URL, and whether it is the primary).</summary>
public sealed record OllamaEndpoint(string Name, string Url, bool Primary);

/// <summary>Runtime health and usage for one endpoint. Reset on process restart.</summary>
public sealed record OllamaEndpointStatus(
    string Name,
    string Url,
    bool Primary,
    IReadOnlyList<string> Models,
    bool Healthy,
    DateTimeOffset? LastCheckedAt,
    long SuccessCount,
    long FailureCount,
    DateTimeOffset? NextRetryAt);

/// <summary>
/// Tracks Ollama endpoints and their health, and picks the endpoint a call uses. A failed endpoint backs off
/// exponentially (2 s doubling, capped at 5 min). Model lists come from querying each endpoint, not from config.
/// </summary>
public sealed class OllamaEndpointRegistry
{
    private static readonly TimeSpan BaseBackoff = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    private sealed class Entry
    {
        public required string Name;
        public required string Url;
        public required bool Primary;
        public List<string> Models = [];
        public bool Healthy = true;
        public DateTimeOffset? LastCheckedAt;
        public long SuccessCount;
        public long FailureCount;
        public int ConsecutiveFailures;
        public DateTimeOffset? NextRetryAt;
    }

    private readonly object _lock = new();
    private readonly List<Entry> _entries;
    private readonly OllamaSelectStrategy _strategy;
    private readonly Func<DateTimeOffset> _now;
    private int _cursor = -1;

    public OllamaEndpointRegistry(IEnumerable<OllamaEndpoint> endpoints, OllamaSelectStrategy strategy, Func<DateTimeOffset>? now = null)
    {
        _strategy = strategy;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _entries = endpoints.Select(e => new Entry { Name = e.Name, Url = e.Url, Primary = e.Primary }).ToList();

        // With no flagged primary, the first endpoint is the fallback target.
        if (_entries.Count > 0 && !_entries.Any(e => e.Primary))
        {
            _entries[0].Primary = true;
        }
    }

    /// <summary>The endpoint for the next call, or null when none is configured.</summary>
    public OllamaEndpointStatus? Select(string? explicitName = null)
    {
        lock (_lock)
        {
            if (_entries.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(explicitName))
            {
                Entry? named = _entries.FirstOrDefault(e => string.Equals(e.Name, explicitName, StringComparison.OrdinalIgnoreCase));
                return Status(named is { Healthy: true } ? named : Primary());
            }

            return Status(_strategy switch
            {
                OllamaSelectStrategy.RoundRobin => RoundRobin(),
                OllamaSelectStrategy.Explicit => Primary(),
                _ => Failover(),
            });
        }
    }

    /// <summary>Records a successful call: the endpoint is healthy and its backoff clears.</summary>
    public void RecordSuccess(string name)
    {
        lock (_lock)
        {
            Entry? entry = Find(name);
            if (entry is null)
            {
                return;
            }

            entry.SuccessCount++;
            entry.ConsecutiveFailures = 0;
            entry.NextRetryAt = null;
            entry.Healthy = true;
        }
    }

    /// <summary>Records a failed call: the endpoint is unhealthy and backs off.</summary>
    public void RecordFailure(string name)
    {
        lock (_lock)
        {
            Entry? entry = Find(name);
            if (entry is null)
            {
                return;
            }

            entry.FailureCount++;
            Back(entry);
        }
    }

    /// <summary>Records a probe result. A healthy probe stores the endpoint's model names.</summary>
    public void RecordProbe(string name, bool healthy, IReadOnlyList<string>? models)
    {
        lock (_lock)
        {
            Entry? entry = Find(name);
            if (entry is null)
            {
                return;
            }

            entry.LastCheckedAt = _now();
            if (healthy)
            {
                entry.Healthy = true;
                entry.ConsecutiveFailures = 0;
                entry.NextRetryAt = null;
                if (models is not null)
                {
                    entry.Models = [.. models];
                }
            }
            else
            {
                entry.Healthy = false;
                Back(entry);
            }
        }
    }

    public IReadOnlyList<OllamaEndpointStatus> All()
    {
        lock (_lock)
        {
            return _entries.Select(Status).ToList();
        }
    }

    /// <summary>Queries an endpoint's installed models (GET {url}/api/tags). Never throws; a failure is reported.</summary>
    public static async Task<(bool Ok, IReadOnlyList<string> Models, string? Error)> ProbeAsync(HttpClient http, string url, CancellationToken ct = default)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var response = await http.GetAsync(new Uri(new Uri(url.TrimEnd('/') + "/"), "api/tags"), timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (false, [], $"HTTP {(int)response.StatusCode}");
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            var models = new List<string>();
            if (doc.RootElement.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in list.EnumerateArray())
                {
                    if (m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                    {
                        models.Add(n.GetString()!);
                    }
                }
            }

            return (true, models, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or UriFormatException)
        {
            return (false, [], ex.Message);
        }
    }

    private void Back(Entry entry)
    {
        entry.Healthy = false;
        entry.ConsecutiveFailures++;
        double seconds = Math.Min(BaseBackoff.TotalSeconds * Math.Pow(2, entry.ConsecutiveFailures - 1), MaxBackoff.TotalSeconds);
        entry.NextRetryAt = _now().AddSeconds(seconds);
        entry.LastCheckedAt = _now();
    }

    private bool Eligible(Entry entry) => entry.NextRetryAt is null || entry.NextRetryAt <= _now();

    private Entry Primary() => _entries.FirstOrDefault(e => e.Primary) ?? _entries[0];

    private Entry Failover()
    {
        Entry primary = Primary();
        if (primary.Healthy && Eligible(primary))
        {
            return primary;
        }

        return _entries.FirstOrDefault(e => e.Healthy && Eligible(e))
            ?? _entries.Where(e => e.NextRetryAt.HasValue).OrderBy(e => e.NextRetryAt).FirstOrDefault()
            ?? primary;
    }

    private Entry RoundRobin()
    {
        List<Entry> healthy = _entries.Where(e => e.Healthy && Eligible(e)).ToList();
        if (healthy.Count == 0)
        {
            return Failover();
        }

        _cursor = (_cursor + 1) % healthy.Count;
        return healthy[_cursor];
    }

    private Entry? Find(string name) => _entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    private static OllamaEndpointStatus Status(Entry e) => new(
        e.Name, e.Url, e.Primary, e.Models.ToArray(), e.Healthy, e.LastCheckedAt, e.SuccessCount, e.FailureCount, e.NextRetryAt);
}
