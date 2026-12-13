using System;
using System.Collections.Generic;
using AiDevHelpers.Bridge;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AiDevHelpers.Bridge.Tests;

public sealed class EventHubTests
{
    private static JObject Parse(string line) => JObject.Parse(line);

    [Fact]
    public void Subscriber_receives_published_events_in_order_with_sequence_numbers()
    {
        var hub = new EventHub();
        var subscriber = hub.Subscribe(null);

        hub.Publish("buildBegin", new { scope = "solution" });
        hub.Publish("buildDone", null);

        var first = Parse(subscriber.Next()!);
        var second = Parse(subscriber.Next()!);
        Assert.Equal("buildBegin", (string?)first["event"]);
        Assert.Equal(1L, (long?)first["seq"]);
        Assert.Equal("buildDone", (string?)second["event"]);
        Assert.Equal(2L, (long?)second["seq"]);
        Assert.Null(subscriber.Next());
    }

    [Fact]
    public void Subscriber_with_names_receives_only_those_events()
    {
        var hub = new EventHub();
        var subscriber = hub.Subscribe(new[] { "buildDone" });

        hub.Publish("buildBegin", null);
        hub.Publish("buildDone", null);

        Assert.Equal("buildDone", (string?)Parse(subscriber.Next()!)["event"]);
        Assert.Null(subscriber.Next());
    }

    [Fact]
    public void Full_queue_drops_oldest_and_reports_the_drop_count_first()
    {
        var hub = new EventHub();
        var subscriber = hub.Subscribe(null);

        for (var i = 0; i < EventSubscriber.Capacity + 3; i++)
        {
            hub.Publish("documentSaved", new { i });
        }

        var dropped = Parse(subscriber.Next()!);
        Assert.Equal("dropped", (string?)dropped["event"]);
        Assert.Equal(3L, (long?)dropped["data"]?["count"]);

        var oldest = Parse(subscriber.Next()!);
        Assert.Equal(3L, (long?)oldest["data"]?["i"]);
    }

    [Fact]
    public void Unsubscribed_subscriber_gets_no_more_events_and_the_reason()
    {
        var hub = new EventHub();
        var subscriber = hub.Subscribe(null);

        hub.Unsubscribe(subscriber, "unsubscribed");
        hub.Publish("buildDone", null);

        Assert.True(subscriber.IsClosed);
        Assert.Equal("unsubscribed", subscriber.CloseReason);
        Assert.Null(subscriber.Next());
        Assert.Equal(0, hub.Count);
    }

    [Fact]
    public void CloseAll_closes_every_subscriber_with_the_reason()
    {
        var hub = new EventHub();
        var a = hub.Subscribe(null);
        var b = hub.Subscribe(null);

        hub.CloseAll("bridgeStopped");

        Assert.Equal("bridgeStopped", a.CloseReason);
        Assert.Equal("bridgeStopped", b.CloseReason);
        Assert.Equal(0, hub.Count);
    }

    [Fact]
    public void Heartbeat_uses_the_next_sequence_number()
    {
        var hub = new EventHub();
        var subscriber = hub.Subscribe(null);
        hub.Publish("buildBegin", null);
        subscriber.Next();

        var heartbeat = Parse(subscriber.Heartbeat());
        Assert.Equal("heartbeat", (string?)heartbeat["event"]);
        Assert.Equal(2L, (long?)heartbeat["seq"]);
    }
}
