namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>What the feed is reporting: extension startup, the solution, NuGet restore, or a build.</summary>
public enum FeedKind
{
    Startup,
    Solution,
    Restore,
    Build,
}

/// <summary>How the event should read: informational, a warning, or a failure that stays visible.</summary>
public enum FeedSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>One line of the feed.</summary>
public sealed record FeedEvent(DateTimeOffset Time, FeedKind Kind, FeedSeverity Severity, string Text);

/// <summary>
/// A bounded, in-memory list of feed events, newest last. Independent of Visual Studio types: the status bar
/// reads <see cref="Latest"/> and <see cref="Changed"/>.
/// </summary>
public sealed class StatusFeed
{
    private readonly int _capacity;
    private readonly List<FeedEvent> _events = new();
    private readonly object _gate = new();

    public StatusFeed(int capacity = 200)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "The feed must keep at least one event.");
        }

        _capacity = capacity;
    }

    /// <summary>Raised after each event is added, with that event.</summary>
    public event Action<FeedEvent>? Changed;

    /// <summary>The newest event, or null when the feed is empty.</summary>
    public FeedEvent? Latest
    {
        get
        {
            lock (_gate)
            {
                return _events.Count == 0 ? null : _events[_events.Count - 1];
            }
        }
    }

    public void Add(FeedEvent evt)
    {
        lock (_gate)
        {
            _events.Add(evt);
            if (_events.Count > _capacity)
            {
                _events.RemoveRange(0, _events.Count - _capacity);
            }
        }

        Changed?.Invoke(evt);
    }

    /// <summary>A copy of the events, oldest first.</summary>
    public IReadOnlyList<FeedEvent> Snapshot()
    {
        lock (_gate)
        {
            return _events.ToArray();
        }
    }
}
