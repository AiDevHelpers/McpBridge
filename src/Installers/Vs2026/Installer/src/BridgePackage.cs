using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AiDevHelpers.IdeHelpers.Engines;
using AiDevHelpers.Installers.Vs2026.Core;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace AiDevHelpers.Installers.Vs2026.Installer;

/// <summary>Starts this Visual Studio instance's IDE bridge when the package loads. UI and registration only; logic is in the Core library.</summary>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
#pragma warning disable CS0618 // The VSIX manifest is the product record; this attribute still feeds the About box until the manifest carries it.
[InstalledProductRegistration("AiDevHelpers IDE Bridge", "Named-pipe bridge for IDE tools", "0.1.1")]
#pragma warning restore CS0618
[Guid(BridgePackage.PackageGuidString)]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideToolWindow(typeof(BridgeToolWindow))]
[ProvideAutoLoad(VSConstants.UICONTEXT.NoSolution_string, PackageAutoLoadFlags.BackgroundLoad)]
[ProvideAutoLoad(VSConstants.UICONTEXT.SolutionExists_string, PackageAutoLoadFlags.BackgroundLoad)]
public sealed class BridgePackage : AsyncPackage
{
    public const string PackageGuidString = "774B5915-DC74-4FB8-AE6F-A8EF4A7187F7";

    private BridgeHost? _host;
    private FeedSession? _feed;
    private FeedHubBridge? _feedBridge;
    private UIContext? _fullyLoaded;

    protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        await base.InitializeAsync(cancellationToken, progress);
        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        // The feed starts first, so its "Extension started" line is the first thing the status bar shows.
        var statusbar = await GetServiceAsync(typeof(SVsStatusbar)) as IVsStatusbar;
        if (statusbar is not null)
        {
            _feed = FeedBootstrap.Start(new StatusFeed(), new StatusbarTextSink(statusbar), () => DateTimeOffset.Now);
            _feedBridge = new FeedHubBridge(_feed.Recorder);
            _fullyLoaded = KnownUIContexts.SolutionExistsAndFullyLoadedContext;
            _fullyLoaded.UIContextChanged += OnFullyLoadedChanged;
            if (_fullyLoaded.IsActive)
            {
                _feed.Recorder.SolutionFullyLoaded();
            }
        }

        int pid;
        using (var process = System.Diagnostics.Process.GetCurrentProcess())
        {
            pid = process.Id;
        }

        var dte = (DTE2?)await GetServiceAsync(typeof(DTE))
            ?? throw new InvalidOperationException(AiDevHelpers.IdeHelpers.Engines.Strings.Get("DteUnavailable"));

        _host = BridgeHost.Start(dte, pid, async run => { await JoinableTaskFactory.SwitchToMainThreadAsync(); return run(); });
        _host.CallerSeen += OnCallerSeen;

        if (_feedBridge is not null)
        {
            _host.Published += _feedBridge.OnPublished;
        }

        await BridgeStatusCommand.InitializeAsync(this);
    }

    private void OnFullyLoadedChanged(object? sender, EventArgs e)
    {
        if (_feed is not null && sender is UIContext { IsActive: true })
        {
            _feed.Recorder.SolutionFullyLoaded();
        }
    }

    // The bridge answers calls on a pipe thread; the status bar is UI-thread only. The feed decides whether the caller shows.
    private void OnCallerSeen(AiDevHelpers.IdeHelpers.Core.ChatCaller caller)
    {
        var shortId = caller.Id.Length > 8 ? caller.Id.Substring(0, 8) : caller.Id;
        var label = caller.Title ?? shortId;
        var text = caller.Branch is { Length: > 0 } branch ? label + " [" + branch + "]" : label;
        _ = JoinableTaskFactory.RunAsync(async () =>
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync();
            _feed?.ShowCaller(text);
        });
    }

    // NuGet raises restore events on its own threads; the feed is UI-thread only.

    private void OnRestoreStarted() => RunOnUiThread(recorder => recorder.RestoreStarted());

    private void OnRestoreFinished() => RunOnUiThread(recorder => recorder.RestoreFinished(succeeded: true));

    private void RunOnUiThread(Action<FeedRecorder> record)
    {
        _ = JoinableTaskFactory.RunAsync(async () =>
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync();
            if (_feed is not null)
            {
                record(_feed.Recorder);
            }
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_fullyLoaded is not null)
            {
                _fullyLoaded.UIContextChanged -= OnFullyLoadedChanged;
            }

            if (_host is not null && _feedBridge is not null)
            {
                _host.Published -= _feedBridge.OnPublished;
            }

            _host?.Dispose();
            _feed?.Dispose();
        }

        base.Dispose(disposing);
    }
}
