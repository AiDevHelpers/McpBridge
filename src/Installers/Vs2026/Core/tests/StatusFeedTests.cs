using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class StatusFeedTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    private static FeedEvent Ev(int seconds, string text) =>
        new(T0.AddSeconds(seconds), FeedKind.Solution, FeedSeverity.Info, text);

    [Fact]
    public void Latest_is_the_last_event_added_and_Snapshot_keeps_order()
    {
        var feed = new StatusFeed(capacity: 10);

        feed.Add(Ev(1, "first"));
        feed.Add(Ev(2, "second"));

        Assert.Equal("second", feed.Latest!.Text);
        Assert.Equal(new[] { "first", "second" }, feed.Snapshot().Select(e => e.Text));
    }

    [Fact]
    public void The_feed_keeps_only_the_newest_events_up_to_its_capacity()
    {
        var feed = new StatusFeed(capacity: 3);

        for (var i = 1; i <= 5; i++)
        {
            feed.Add(Ev(i, $"e{i}"));
        }

        Assert.Equal(new[] { "e3", "e4", "e5" }, feed.Snapshot().Select(e => e.Text));
    }

    [Fact]
    public void An_empty_feed_has_no_latest_event()
    {
        var feed = new StatusFeed(capacity: 3);

        Assert.Null(feed.Latest);
        Assert.Empty(feed.Snapshot());
    }

    [Fact]
    public void Adding_an_event_raises_Changed_with_that_event()
    {
        var feed = new StatusFeed(capacity: 3);
        FeedEvent? seen = null;
        feed.Changed += e => seen = e;

        var added = Ev(1, "ready");
        feed.Add(added);

        Assert.Equal(added, seen);
    }

    [Fact]
    public void A_zero_capacity_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new StatusFeed(capacity: 0));
    }
}
