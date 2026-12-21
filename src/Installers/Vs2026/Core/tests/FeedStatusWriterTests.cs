using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class FeedStatusWriterTests
{
    private sealed class FakeSink : IStatusTextSink
    {
        public List<string> Calls { get; } = new();
        public void SetText(string text) => Calls.Add("text:" + text);
        public void Freeze() => Calls.Add("freeze");
        public void Release() => Calls.Add("release");
    }

    private static FeedEvent Ev(FeedSeverity sev, string text) => new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), FeedKind.Build, sev, text);

    [Fact]
    public void An_informational_event_sets_the_text_and_releases_nothing()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();
        using var writer = new FeedStatusWriter(feed, sink);

        feed.Add(Ev(FeedSeverity.Info, "Build succeeded"));

        Assert.Equal(new[] { "text:Build succeeded" }, sink.Calls);
    }

    [Fact]
    public void A_failure_freezes_the_bar_so_VS_cannot_overwrite_it()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();
        using var writer = new FeedStatusWriter(feed, sink);

        feed.Add(Ev(FeedSeverity.Error, "Build failed: 1 project(s)"));

        Assert.Equal(new[] { "text:Build failed: 1 project(s)", "freeze" }, sink.Calls);
    }

    [Fact]
    public void The_next_event_releases_a_failure_freeze_before_it_sets_text()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();
        using var writer = new FeedStatusWriter(feed, sink);
        feed.Add(Ev(FeedSeverity.Error, "Build failed: 1 project(s)"));

        feed.Add(Ev(FeedSeverity.Info, "Ready"));

        Assert.Equal(new[] { "text:Build failed: 1 project(s)", "freeze", "release", "text:Ready" }, sink.Calls);
    }

    [Fact]
    public void Dispose_releases_a_held_freeze_and_stops_writing()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();
        var writer = new FeedStatusWriter(feed, sink);
        feed.Add(Ev(FeedSeverity.Error, "Build failed: 1 project(s)"));

        writer.Dispose();
        feed.Add(Ev(FeedSeverity.Info, "later"));

        Assert.Equal("release", sink.Calls[sink.Calls.Count - 1]);
        Assert.DoesNotContain("text:later", sink.Calls);
    }

    [Fact]
    public void ShowCaller_OnAnIdleFeed_WritesTheCallerText()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();
        using var writer = new FeedStatusWriter(feed, sink);

        writer.ShowCaller("Plan units [feat/b]");

        Assert.Equal(new[] { "text:Plan units [feat/b]" }, sink.Calls);
    }

    [Fact]
    public void ShowCaller_OnAFrozenFeed_LeavesTheFailureOnTheBar()
    {
        var feed = new StatusFeed();
        var sink = new FakeSink();
        using var writer = new FeedStatusWriter(feed, sink);
        feed.Add(Ev(FeedSeverity.Error, "Build failed: 1 project(s)"));

        writer.ShowCaller("Plan units [feat/b]");

        Assert.DoesNotContain("text:Plan units [feat/b]", sink.Calls);
    }
}

