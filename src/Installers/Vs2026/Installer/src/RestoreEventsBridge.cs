using System;
using NuGet.SolutionRestoreManager;
using NuGet.VisualStudio;

namespace AiDevHelpers.Installers.Vs2026.Installer;

/// <summary>
/// Subscribes to NuGet's solution restore events. NuGet raises them on its own threads; the callbacks
/// are the caller's to marshal to the UI thread. These events do not report failure, so Finished is always success.
/// </summary>
internal sealed class RestoreEventsBridge : IDisposable
{
    private readonly VsRestoreProgressEvents _events;
    private readonly SolutionRestoreEventHandler _onStarted;
    private readonly SolutionRestoreEventHandler _onFinished;

    public RestoreEventsBridge(VsRestoreProgressEvents events, Action started, Action finished)
    {
        _events = events;
        _onStarted = _ => started();
        _onFinished = _ => finished();
        _events.SolutionRestoreStarted += _onStarted;
        _events.SolutionRestoreFinished += _onFinished;
    }

    public void Dispose()
    {
        _events.SolutionRestoreStarted -= _onStarted;
        _events.SolutionRestoreFinished -= _onFinished;
    }
}
