using AiDevHelpers.IdeHelpers.Vs;
using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class FeedHubBridgeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    private static (StatusFeed Feed, FeedHubBridge Bridge) New()
    {
        var feed = new StatusFeed(capacity: 50);
        return (feed, new FeedHubBridge(new FeedRecorder(feed, () => Now)));
    }

    [Fact]
    public void A_solution_opened_event_records_opening()
    {
        var (feed, bridge) = New();

        bridge.OnPublished("solutionOpened", new { solution = "C:\\s.sln" });

        Assert.Equal("Solution opening", feed.Latest!.Text);
    }

    [Fact]
    public void A_build_reports_the_number_of_distinct_failed_projects()
    {
        var (feed, bridge) = New();

        bridge.OnPublished("buildBegin", new { scope = "Solution", action = "Build" });
        bridge.OnPublished("projectBuildDone", BuildEventPayloads.Done("A.csproj", "Debug", "Any CPU", success: false));
        bridge.OnPublished("projectBuildDone", BuildEventPayloads.Done("A.csproj", "Debug", "Any CPU", success: false));
        bridge.OnPublished("projectBuildDone", BuildEventPayloads.Done("B.csproj", "Debug", "Any CPU", success: false));
        bridge.OnPublished("projectBuildDone", BuildEventPayloads.Done("C.csproj", "Debug", "Any CPU", success: true));
        bridge.OnPublished("buildDone", new { scope = "Solution", action = "Build" });

        Assert.Equal("Build failed: 2 project(s)", feed.Latest!.Text);
        Assert.Equal(FeedSeverity.Error, feed.Latest.Severity);
    }

    [Fact]
    public void A_clean_build_reports_succeeded_and_a_new_build_forgets_old_failures()
    {
        var (feed, bridge) = New();

        bridge.OnPublished("buildBegin", new { scope = "Solution", action = "Build" });
        bridge.OnPublished("projectBuildDone", BuildEventPayloads.Done("A.csproj", "Debug", "Any CPU", success: false));
        bridge.OnPublished("buildDone", new { scope = "Solution", action = "Build" });
        bridge.OnPublished("buildBegin", new { scope = "Solution", action = "Build" });
        bridge.OnPublished("projectBuildDone", BuildEventPayloads.Done("A.csproj", "Debug", "Any CPU", success: true));
        bridge.OnPublished("buildDone", new { scope = "Solution", action = "Build" });

        Assert.Equal("Build succeeded", feed.Latest!.Text);
    }

    [Fact]
    public void Project_begin_and_unrelated_events_add_nothing()
    {
        var (feed, bridge) = New();

        bridge.OnPublished("projectBuildBegin", BuildEventPayloads.Begin("A.csproj", "Debug", "Any CPU"));
        bridge.OnPublished("enterRunMode", new { reason = "x" });

        Assert.Empty(feed.Snapshot());
    }
}
