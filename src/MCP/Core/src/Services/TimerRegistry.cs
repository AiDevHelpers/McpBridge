namespace AiDevHelpers.MCP.Core.Services;

/// <summary>A timer that fired: its id and message, and when it fired.</summary>
public sealed record TimerEvent(string TimerId, string Message, DateTimeOffset FiredAt, long Seq = 0);

/// <summary>One poll: the events after a cursor, the cursor to continue from, whether events were lost, and whether more remain.</summary>
public sealed record PollResult(IReadOnlyList<TimerEvent> Events, long Cursor, bool Truncated, bool HasMore);

/// <summary>A timer waiting to fire.</summary>
public sealed record TimerInfo(string Id, bool Repeat, DateTimeOffset NextDue, string Message, int IdleTtlMinutes);

/// <summary>The result of a start or cancel. Error is a code, not user text; the tools map it to a message.</summary>
public sealed record TimerResult(bool Ok, string? Id, string? Error);

/// <summary>An owner's waiting timers and the events it has not read yet.</summary>
public sealed record TimerListing(IReadOnlyList<TimerInfo> Timers, IReadOnlyList<TimerEvent> Events);

/// <summary>
/// Tells an owner's session that timer events are waiting. Throws ObjectDisposedException when the session is gone, which drops
/// the owner's timers. Any other exception is treated as transient: the events stay queued and the timers keep running.
/// </summary>
public interface ITimerSink
{
    Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct);
}

/// <summary>
/// Timers owned by MCP sessions. Each owner sees only its own timers and events. Caps, duration and idle limits are enforced here;
/// time comes from TimeProvider so tests can advance it. Not persisted: a restart drops every timer.
/// </summary>
public sealed class TimerRegistry
{
    public const int MinSeconds = 1;
    public const int MaxSeconds = 1800;
    public const int DefaultIdleTtlMinutes = 30;
    public const int MaxIdleTtlMinutes = 1440;
    public const int MaxEventsPerOwner = 50;
    public const int MaxIdLength = 64;

    private sealed class Entry
    {
        public required string Owner { get; init; }
        public required string Id { get; init; }
        public required bool Repeat { get; init; }
        public required TimeSpan Interval { get; init; }
        public required DateTimeOffset NextDue { get; set; }
        public required string Message { get; init; }
        public required int IdleTtlMinutes { get; init; }
    }

    private readonly TimeProvider _time;
    private readonly ITimerSink _sink;
    private readonly int _perOwner;
    private readonly int _total;
    private readonly object _gate = new();
    private readonly Dictionary<(string Owner, string Id), Entry> _entries = [];
    private readonly Dictionary<string, List<TimerEvent>> _log = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _ownerSeq = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _readSeq = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastActivity = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _ttlMinutes = new(StringComparer.Ordinal);

    public TimerRegistry(TimeProvider time, ITimerSink sink, int perOwner, int total)
    {
        _time = time;
        _sink = sink;
        _perOwner = perOwner;
        _total = total;
    }

    /// <summary>Registers a timer. Refused with a code when the id is invalid or taken by this owner, a cap is full, or a bound is broken.</summary>
    public TimerResult Start(string owner, string id, TimeSpan delay, bool repeat, string message, int? idleTtlMinutes)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaxIdLength)
        {
            return new TimerResult(false, null, "bad_id");
        }

        if (delay.TotalSeconds < MinSeconds || delay.TotalSeconds > MaxSeconds)
        {
            return new TimerResult(false, null, "bad_duration");
        }

        var ttl = idleTtlMinutes ?? DefaultIdleTtlMinutes;
        if (ttl < 1 || ttl > MaxIdleTtlMinutes)
        {
            return new TimerResult(false, null, "bad_idle_ttl");
        }

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_entries.ContainsKey((owner, id)))
            {
                return new TimerResult(false, null, "duplicate_id");
            }

            if (_entries.Values.Count(e => e.Owner == owner) >= _perOwner)
            {
                return new TimerResult(false, null, "owner_cap");
            }

            if (_entries.Count >= _total)
            {
                return new TimerResult(false, null, "total_cap");
            }

            _entries[(owner, id)] = new Entry
            {
                Owner = owner,
                Id = id,
                Repeat = repeat,
                Interval = delay,
                NextDue = now + delay,
                Message = message,
                IdleTtlMinutes = ttl,
            };
            _lastActivity[owner] = now;
            RecomputeTtl(owner);
            return new TimerResult(true, id, null);
        }
    }

    /// <summary>Cancels one of this owner's timers. Another owner's timer is reported as not found.</summary>
    public TimerResult Cancel(string owner, string id)
    {
        lock (_gate)
        {
            _lastActivity[owner] = _time.GetUtcNow();
            var removed = _entries.Remove((owner, id));
            RecomputeTtl(owner);
            return removed ? new TimerResult(true, id, null) : new TimerResult(false, id, "not_found");
        }
    }

    /// <summary>This owner's waiting timers and its unread events. Reading the events clears them. touch: false leaves the idle clock alone.</summary>
    public TimerListing List(string owner, bool touch = true)
    {
        lock (_gate)
        {
            if (touch)
            {
                _lastActivity[owner] = _time.GetUtcNow();
            }

            var timers = _entries.Values
                .Where(e => e.Owner == owner)
                .OrderBy(e => e.Id, StringComparer.Ordinal)
                .Select(e => new TimerInfo(e.Id, e.Repeat, e.NextDue, e.Message, e.IdleTtlMinutes))
                .ToList();

            var events = new List<TimerEvent>();
            var read = _readSeq.TryGetValue(owner, out var r) ? r : 0;
            if (_log.TryGetValue(owner, out var log))
            {
                events.AddRange(log.Where(e => e.Seq > read));
            }

            _readSeq[owner] = _ownerSeq.TryGetValue(owner, out var head) ? head : 0;
            return new TimerListing(timers, events);
        }
    }

    /// <summary>Fires every due timer: queues its event, then re-arms a repeating timer from now (missed ticks are not replayed). Pushes to each owner that got events.</summary>
    public async Task TickAsync(CancellationToken ct)
    {
        Dictionary<string, List<TimerEvent>> fired = new(StringComparer.Ordinal);
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            foreach (var entry in _entries.Values.Where(e => e.NextDue <= now).ToList())
            {
                var evt = new TimerEvent(entry.Id, entry.Message, now);
                evt = Enqueue(entry.Owner, evt);
                if (!fired.TryGetValue(entry.Owner, out var list))
                {
                    list = [];
                    fired[entry.Owner] = list;
                }

                list.Add(evt);

                if (entry.Repeat)
                {
                    entry.NextDue = now + entry.Interval;
                }
                else
                {
                    _entries.Remove((entry.Owner, entry.Id));
                    RecomputeTtl(entry.Owner);
                }
            }
        }

        foreach (var (owner, events) in fired)
        {
            try
            {
                await _sink.DeliverAsync(owner, events, ct).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                Forget(owner);
            }
            catch (IOException)
            {
                // Transient: the events stay queued and the timers keep running.
            }
        }
    }

    /// <summary>Drops every owner that has been idle longer than its largest timer TTL, with its timers and unread events.</summary>
    public void SweepIdle()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            foreach (var owner in _lastActivity.Keys.ToList())
            {
                var ttl = _ttlMinutes.TryGetValue(owner, out var minutes) ? minutes : DefaultIdleTtlMinutes;
                if (now - _lastActivity[owner] >= TimeSpan.FromMinutes(ttl))
                {
                    Forget(owner);
                }
            }
        }
    }

    // Caller holds _gate. An owner with no timers left keeps the default TTL.
    private void RecomputeTtl(string owner)
    {
        var max = _entries.Values.Where(e => e.Owner == owner).Select(e => (int?)e.IdleTtlMinutes).Max();
        _ttlMinutes[owner] = max ?? DefaultIdleTtlMinutes;
    }

    // Caller holds _gate, except where TickAsync forgets an owner after a failed send; it re-enters the lock through Forget.
    private TimerEvent Enqueue(string owner, TimerEvent evt)
    {
        var seq = (_ownerSeq.TryGetValue(owner, out var last) ? last : 0) + 1;
        _ownerSeq[owner] = seq;
        var stamped = evt with { Seq = seq };
        if (!_log.TryGetValue(owner, out var log))
        {
            log = [];
            _log[owner] = log;
        }

        log.Add(stamped);
        while (log.Count > MaxEventsPerOwner)
        {
            log.RemoveAt(0);
        }

        return stamped;
    }

    /// <summary>The owner's last sequence number (0 when it has none). A cursor past this is invalid.</summary>
    public long Head(string owner)
    {
        lock (_gate)
        {
            return _ownerSeq.TryGetValue(owner, out var head) ? head : 0;
        }
    }

    /// <summary>
    /// Events after <paramref name="after"/>, up to <paramref name="max"/>. A null cursor starts from now (no backlog). An
    /// older cursor replays what is still retained; events lost to the cap set Truncated and the poll resumes at the oldest kept.
    /// Reading does not remove anything, so the same cursor replays the same events.
    /// </summary>
    public PollResult Poll(string owner, long? after, int max)
    {
        lock (_gate)
        {
            _lastActivity[owner] = _time.GetUtcNow();
            var head = _ownerSeq.TryGetValue(owner, out var h) ? h : 0;
            if (after is null)
            {
                return new PollResult([], head, Truncated: false, HasMore: false);
            }

            var log = _log.TryGetValue(owner, out var l) ? l : [];
            var oldest = log.Count == 0 ? head + 1 : log[0].Seq;
            var truncated = after.Value < oldest - 1;
            var from = truncated ? oldest - 1 : after.Value;
            var picked = log.Where(e => e.Seq > from).Take(Math.Max(1, max)).ToList();
            var cursor = picked.Count > 0 ? picked[^1].Seq : from;
            return new PollResult(picked, cursor, truncated, log.Any(e => e.Seq > cursor));
        }
    }

    private void Forget(string owner)
    {
        lock (_gate)
        {
            foreach (var key in _entries.Keys.Where(k => k.Owner == owner).ToList())
            {
                _entries.Remove(key);
            }

            _log.Remove(owner);
            _ownerSeq.Remove(owner);
            _readSeq.Remove(owner);
            _lastActivity.Remove(owner);
            _ttlMinutes.Remove(owner);
        }
    }
}
