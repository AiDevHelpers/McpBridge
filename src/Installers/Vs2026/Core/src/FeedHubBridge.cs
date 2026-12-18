using System;
using System.Collections.Generic;
using AiDevHelpers.IdeHelpers.Vs;

namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>
/// Turns the events the bridge publishes into feed records. Failed projects are counted between
/// buildBegin and buildDone, so one project that fails twice counts once.
/// </summary>
public sealed class FeedHubBridge
{
    private readonly FeedRecorder _recorder;
    private readonly HashSet<string> _failedProjects = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates the bridge over a recorder.</summary>
    public FeedHubBridge(FeedRecorder recorder) => _recorder = recorder;

    /// <summary>Handles one published event. Unknown names are ignored.</summary>
    public void OnPublished(string name, object? data)
    {
        switch (name)
        {
            case "solutionOpened":
                _recorder.SolutionOpening();
                break;
            case "buildBegin":
                _failedProjects.Clear();
                _recorder.BuildStarted();
                break;
            case "projectBuildDone":
                if (data is ProjectBuildEvent { Ok: false } failed)
                {
                    _failedProjects.Add(failed.Project);
                }
                break;
            case "buildDone":
                _recorder.BuildFinished(_failedProjects.Count);
                _failedProjects.Clear();
                break;
        }
    }
}
