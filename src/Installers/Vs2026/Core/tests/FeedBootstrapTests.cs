using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class FeedBootstrapTests
{
    private sealed class FakeSink : IStatusTextSink
    {
        public List<string> Texts { get; } = new();
        public void SetText(string text) => Texts.Add(text);
        public void Freeze() { }
        public void Release() { }
    }

    [Fact]
    public void The_first_event_is_extension_started_and_the_bar_shows_it_before_anything_else()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();

        using var session = FeedBootstrap.Start(feed, sink, () => new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));

        Assert.Equal(FeedKind.Startup, feed.Snapshot()[0].Kind);
        Assert.Equal("Extension started", feed.Snapshot()[0].Text);
        Assert.Equal(new[] { "Extension started" }, sink.Texts);
    }

    [Fact]
    public void The_session_exposes_a_recorder_that_writes_to_the_same_feed()
    {
        var feed = new StatusFeed();
        using var session = FeedBootstrap.Start(feed, new FakeSink(), () => DateTimeOffset.MinValue);

        session.Recorder.BuildFinished(failedProjects: 0);

        Assert.Equal("Build succeeded", feed.Latest!.Text);
    }

    [Fact]
    public void Disposing_the_session_stops_the_bar_being_written()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();
        var session = FeedBootstrap.Start(feed, sink, () => DateTimeOffset.MinValue);

        session.Dispose();
        feed.Add(new FeedEvent(DateTimeOffset.MinValue, FeedKind.Build, FeedSeverity.Info, "late"));

        Assert.DoesNotContain("late", sink.Texts);
    }
}
