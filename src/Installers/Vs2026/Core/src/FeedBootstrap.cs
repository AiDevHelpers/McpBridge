namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>The feed, its status writer and its recorder, owned together. Dispose releases the status bar.</summary>
public sealed class FeedSession : IDisposable
{
    private readonly FeedStatusWriter _writer;

    internal FeedSession(FeedRecorder recorder, FeedStatusWriter writer)
    {
        Recorder = recorder;
        _writer = writer;
    }

    /// <summary>Records solution, restore and build signals into the feed.</summary>
    public FeedRecorder Recorder { get; }

    /// <summary>Shows the caller's chat on the bar when the feed is idle. See <see cref="FeedStatusWriter.ShowCaller"/>.</summary>
    public void ShowCaller(string text) => _writer.ShowCaller(text);

    public void Dispose() => _writer.Dispose();

}

/// <summary>
/// Starts the feed before anything else reports to it: the status writer is attached first, then the first event
/// ("Extension started") is added so the bar shows it at once.
/// </summary>
public static class FeedBootstrap
{
    public static FeedSession Start(StatusFeed feed, IStatusTextSink sink, Func<DateTimeOffset> clock)
    {
        if (feed is null) throw new ArgumentNullException(nameof(feed));
        if (sink is null) throw new ArgumentNullException(nameof(sink));
        if (clock is null) throw new ArgumentNullException(nameof(clock));

        var writer = new FeedStatusWriter(feed, sink);
        var recorder = new FeedRecorder(feed, clock);
        feed.Add(new FeedEvent(clock(), FeedKind.Startup, FeedSeverity.Info, "Extension started"));
        return new FeedSession(recorder, writer);
    }
}
