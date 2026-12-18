using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class FeedRecorderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    private static (StatusFeed Feed, FeedRecorder Recorder) New()
    {
        var feed = new StatusFeed(capacity: 50);
        return (feed, new FeedRecorder(feed, () => Now));
    }

    [Fact]
    public void A_solution_is_ready_only_after_it_is_fully_loaded_and_restore_has_finished()
    {
        var (feed, rec) = New();

        rec.SolutionOpening();
        rec.SolutionFullyLoaded();

        Assert.Equal("Ready", feed.Latest!.Text);
        Assert.Equal(FeedSeverity.Info, feed.Latest.Severity);
    }

    [Fact]
    public void While_restore_is_running_a_loaded_solution_is_not_ready_yet()
    {
        var (feed, rec) = New();

        rec.RestoreStarted();
        rec.SolutionFullyLoaded();

        Assert.Equal("Solution loaded, restoring NuGet packages", feed.Latest!.Text);
    }

    [Fact]
    public void A_restore_that_finishes_after_load_makes_the_solution_ready()
    {
        var (feed, rec) = New();
        rec.RestoreStarted();
        rec.SolutionFullyLoaded();

        rec.RestoreFinished(succeeded: true);

        Assert.Equal("Ready", feed.Latest!.Text);
    }

    [Fact]
    public void A_failed_restore_is_an_error_that_stays_visible()
    {
        var (feed, rec) = New();

        rec.RestoreStarted();
        rec.RestoreFinished(succeeded: false);

        Assert.Equal("NuGet restore failed", feed.Latest!.Text);
        Assert.Equal(FeedSeverity.Error, feed.Latest.Severity);
        Assert.Equal(FeedKind.Restore, feed.Latest.Kind);
    }

    [Fact]
    public void A_build_reports_its_failed_project_count()
    {
        var (feed, rec) = New();

        rec.BuildStarted();
        rec.BuildFinished(failedProjects: 2);

        Assert.Equal("Build failed: 2 project(s)", feed.Latest!.Text);
        Assert.Equal(FeedSeverity.Error, feed.Latest.Severity);
        Assert.Equal(FeedKind.Build, feed.Latest.Kind);
    }

    [Fact]
    public void A_clean_build_reports_success()
    {
        var (feed, rec) = New();

        rec.BuildFinished(failedProjects: 0);

        Assert.Equal("Build succeeded", feed.Latest!.Text);
        Assert.Equal(FeedSeverity.Info, feed.Latest.Severity);
    }

    [Fact]
    public void Every_event_is_stamped_with_the_recorder_clock()
    {
        var (feed, rec) = New();

        rec.BuildFinished(failedProjects: 0);

        Assert.Equal(Now, feed.Latest!.Time);
    }
}
