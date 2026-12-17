namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>
/// Turns the solution, restore and build signals into feed events. "Ready" means the solution is fully loaded and
/// no NuGet restore is running. Pure logic: the Visual Studio event subscriptions call these methods.
/// </summary>
public sealed class FeedRecorder
{
    private readonly StatusFeed _feed;
    private readonly Func<DateTimeOffset> _clock;
    private bool _loaded;
    private bool _restoring;

    public FeedRecorder(StatusFeed feed, Func<DateTimeOffset> clock)
    {
        _feed = feed ?? throw new ArgumentNullException(nameof(feed));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public void SolutionOpening()
    {
        _loaded = false;
        Add(FeedKind.Solution, FeedSeverity.Info, "Solution opening");
    }

    public void SolutionFullyLoaded()
    {
        _loaded = true;
        ReportSolutionState();
    }

    public void RestoreStarted()
    {
        _restoring = true;
        Add(FeedKind.Restore, FeedSeverity.Info, "Restoring NuGet packages");
    }

    public void RestoreFinished(bool succeeded)
    {
        _restoring = false;
        if (!succeeded)
        {
            Add(FeedKind.Restore, FeedSeverity.Error, "NuGet restore failed");
            return;
        }

        Add(FeedKind.Restore, FeedSeverity.Info, "NuGet restore finished");
        ReportSolutionState();
    }

    public void BuildStarted() => Add(FeedKind.Build, FeedSeverity.Info, "Build started");

    public void BuildFinished(int failedProjects)
    {
        if (failedProjects > 0)
        {
            Add(FeedKind.Build, FeedSeverity.Error, $"Build failed: {failedProjects} project(s)");
            return;
        }

        Add(FeedKind.Build, FeedSeverity.Info, "Build succeeded");
    }

    private void ReportSolutionState()
    {
        if (!_loaded)
        {
            return;
        }

        Add(FeedKind.Solution, FeedSeverity.Info, _restoring ? "Solution loaded, restoring NuGet packages" : "Ready");
    }

    private void Add(FeedKind kind, FeedSeverity severity, string text) =>
        _feed.Add(new FeedEvent(_clock(), kind, severity, text));
}
