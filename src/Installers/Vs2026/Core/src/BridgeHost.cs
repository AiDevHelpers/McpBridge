using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Threading.Tasks;
using AiDevHelpers.Bridge;
using EnvDTE;
using EnvDTE80;

namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>
/// Runs this Visual Studio instance's bridge: the named-pipe server, the instance registry entry,
/// solution-path tracking and the watchdog that restarts the server. Must be started on the UI thread.
/// </summary>
public sealed class BridgeHost : IDisposable
{
    private static readonly TimeSpan WatchdogInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan UiPingTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan UiHungAfter = TimeSpan.FromSeconds(30);

    private volatile bool _uiResponsive = true;
    private DateTime _lastUiAnswerUtc = DateTime.UtcNow;
    private int _uiPingInFlight;

    private readonly DTE2 _dte;
    private readonly int _pid;
    private readonly Func<Func<object>, Task<object>> _runOnMainThread;
    private BridgeServer? _server;
    private SolutionEvents? _solutionEvents;
    private BuildEvents? _buildEvents;
    private DebuggerEvents? _debuggerEvents;
    private DocumentEvents? _documentEvents;
    private readonly EventHub _events = new();

    /// <summary>Raised for every event published to the event pipe, on the thread that published it (the UI thread).</summary>
    public event Action<string, object?>? Published;
    private EventServer? _eventServer;
    private System.Threading.Timer? _watchdog;
    private volatile string? _solutionPath;
    private bool _disposed;

    private BridgeHost(DTE2 dte, int pid, Func<Func<object>, Task<object>> runOnMainThread)
    {
        _dte = dte;
        _pid = pid;
        _runOnMainThread = runOnMainThread;
    }

    /// <summary>Solution path currently open in this instance, or null.</summary>
    public string? SolutionPath => _solutionPath;

    /// <summary>Starts the bridge for this instance.</summary>
    /// <param name="dte">Visual Studio automation object.</param>
    /// <param name="pid">Process id of this Visual Studio instance.</param>
    /// <param name="switchToMainThread">Marshals a call onto the VS UI thread.</param>
    public static BridgeHost Start(DTE2 dte, int pid, Func<Func<object>, Task<object>> runOnMainThread)
    {
        Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
        var host = new BridgeHost(dte, pid, runOnMainThread);
        host.Initialize();
        return host;
    }

    public void Dispose()
    {
        Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watchdog?.Dispose();
        if (_solutionEvents is not null)
        {
            _solutionEvents.Opened -= OnSolutionOpened;
            _solutionEvents.AfterClosing -= OnSolutionAfterClosing;
            _solutionEvents = null;
        }

        if (_buildEvents is not null)
        {
            _buildEvents.OnBuildBegin -= OnBuildBegin;
            _buildEvents.OnBuildDone -= OnBuildDone;
            _buildEvents.OnBuildProjConfigBegin -= OnProjectBuildBegin;
            _buildEvents.OnBuildProjConfigDone -= OnProjectBuildDone;
            _buildEvents = null;
        }

        if (_debuggerEvents is not null)
        {
            _debuggerEvents.OnEnterBreakMode -= OnEnterBreakMode;
            _debuggerEvents.OnEnterRunMode -= OnEnterRunMode;
            _debuggerEvents.OnContextChanged -= OnContextChanged;
            _debuggerEvents = null;
        }

        if (_documentEvents is not null)
        {
            _documentEvents.DocumentSaved -= OnDocumentSaved;
            _documentEvents.DocumentOpened -= OnDocumentOpened;
            _documentEvents.DocumentClosing -= OnDocumentClosing;
            _documentEvents = null;
        }

        _eventServer?.Dispose();
        InstanceRegistry.Remove(_pid);
        _server?.Dispose();
    }

    /// <summary>Raised on the pipe thread when a call names its caller. The bridge package shows it on the status bar.</summary>
    public event Action<ChatCaller>? CallerSeen;

    private void Publish(string name, object? data)

    {
        _events.Publish(name, data);
        Published?.Invoke(name, data);
    }

    // Named so Dispose can unhook them. Lambdas could not be removed.
    private void OnSolutionOpened()
    {
        Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
        UpdateSolutionPath(_dte.Solution?.FullName);
        Publish("solutionOpened", new { solution = _solutionPath });
    }

    private void OnSolutionAfterClosing()
    {
        UpdateSolutionPath(null);
        Publish("solutionClosing", null);
    }

    private void OnBuildBegin(vsBuildScope scope, vsBuildAction action) =>
        Publish("buildBegin", new { scope = scope.ToString(), action = action.ToString() });

    private void OnBuildDone(vsBuildScope scope, vsBuildAction action) =>
        Publish("buildDone", new { scope = scope.ToString(), action = action.ToString() });

    // Per-project events. Named, not lambdas, so Dispose can unhook them.
    private void OnProjectBuildBegin(string project, string projectConfig, string platform, string solutionConfig) =>
        Publish("projectBuildBegin", BuildEventPayloads.Begin(project, projectConfig, platform));

    private void OnProjectBuildDone(string project, string projectConfig, string platform, string solutionConfig, bool success) =>
        Publish("projectBuildDone", BuildEventPayloads.Done(project, projectConfig, platform, success));

    private void OnEnterBreakMode(dbgEventReason reason, ref dbgExecutionAction executionAction) =>
        Publish("enterBreakMode", new { reason = reason.ToString() });

    private void OnEnterRunMode(dbgEventReason reason) =>
        Publish("enterRunMode", new { reason = reason.ToString() });

    private void OnContextChanged(EnvDTE.Process newProcess, EnvDTE.Program newProgram, EnvDTE.Thread newThread, EnvDTE.StackFrame newStackFrame) =>
        Publish("contextChanged", new { process = newProcess?.Name, function = newStackFrame?.FunctionName });

#pragma warning disable VSTHRD010 // DTE document events are raised on the UI thread.
    private void OnDocumentSaved(Document document) => Publish("documentSaved", new { file = document.FullName });

    private void OnDocumentOpened(Document document) => Publish("documentOpened", new { file = document.FullName });

    private void OnDocumentClosing(Document document) => Publish("documentClosing", new { file = document.FullName });
#pragma warning restore VSTHRD010

    // Set by "quiesce" and cleared by "resume". While set, new actions are refused so the server can stop or restart without this
    // instance changing under it.
    private readonly QuiesceGate _quiesce = new QuiesceGate();

    // The MCP server asks each instance to stop taking actions before it stops or restarts. Requests are served one at a time, so this
    // reply comes after the action that is running has finished: that is the "finish the step, then report back" step.
    private object Quiesce()
    {
        _quiesce.Quiesce();
        Publish("serverStopping", new { pid = _pid });
        return new { quiesced = true, pid = _pid };
    }

    // The MCP server sends "resume" when it takes the instance over again. Without it a quiesced instance refuses every action until
    // Visual Studio restarts, because no other path clears the flag.
    private object Resume()
    {
        _quiesce.Resume();
        Publish("serverResumed", new { pid = _pid });
        return new { resumed = true, pid = _pid };
    }

    // The MCP server sends its global dialog settings here. Only values that differ are applied, and a change is published as settingsChanged.
    private object Configure(IdeActions actions, JToken args)
    {
        var changed = new List<string>();
        if (args is JObject
            && args["autoDismissDialogs"] is JValue { Type: JTokenType.Boolean } dismiss
            && actions.AutoDismissDialogs != (bool)dismiss)
        {
            actions.AutoDismissDialogs = (bool)dismiss;
            changed.Add("autoDismissDialogs");
        }

        if (args is JObject
            && args["actionTimeoutSeconds"] is JValue { Type: JTokenType.Integer } seconds
            && (long)seconds is > 0 and <= int.MaxValue
            && (int)seconds is var limitSeconds
            && limitSeconds > 0
            && _server is not null
            && _server.ActionLimit != TimeSpan.FromSeconds(limitSeconds))
        {
            _server.ActionLimit = TimeSpan.FromSeconds(limitSeconds);
            changed.Add("actionTimeoutSeconds");
        }

        if (changed.Count > 0)
        {
            Publish("settingsChanged", new { changed });
        }

        return new { applied = true, changed };
    }

    /// <summary>
    /// Writes the Visual Studio extension's version record for the tray (the same JSON shape as the tray's ComponentVersionStore).
    /// The Bridge targets .NET Framework 4.8, which cannot reference the net10 Contracts project, so the format is repeated here.
    /// A failure only logs: the bridge keeps running without the record.
    /// </summary>
    private static void WriteVersionRecord()
    {
        Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
        try
        {
            var assembly = typeof(BridgeHost).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
                ?? assembly.GetName().Version?.ToString(3)
                ?? "0.0.0";
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "versions");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "visualstudio.json");
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(new { Component = "VisualStudio", Version = version, ReportedUtc = DateTime.UtcNow }));
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            File.Move(temp, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BridgeLog.Write("WARN", Strings.Format("VersionRecordNotWritten", ex.Message));
        }
    }

    private void Initialize()
    {
        Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
        _solutionPath = NullIfEmpty(_dte.Solution?.FullName);

        var actions = new IdeActions(_dte);
        BridgeLog.Write("INFO", $"Visual Studio bridge package initialized for process {_pid}.");
        WriteVersionRecord();
        var pipeName = InstanceRegistry.PipeNameFor(_pid);
        _server = new BridgeServer(
            pipeName,
#pragma warning disable VSTHRD010 // _runOnMainThread marshals the call onto the UI thread before Invoke runs.
            (action, args) => action == "configure"
                ? Task.FromResult<object>(Configure(actions, args))
                : action == "quiesce"
                    ? Task.FromResult<object>(Quiesce())
                    : action == "resume"
                        ? Task.FromResult<object>(Resume())
                        : _quiesce.IsQuiesced
                            ? Task.FromException<object>(new InvalidOperationException(Strings.Get("QuiesceRefused")))
                            : actions.TryInvokeAsync(action, args) ?? _runOnMainThread(() => actions.Invoke(action, args)),
#pragma warning restore VSTHRD010
            () => _solutionPath,
            new DebugBridgeLogger());
        _server.UiResponsive = () => _uiResponsive;
        // An action that never answers usually means a dialog is open on the UI thread. Name the dialogs so the client can act.
        _server.ActionTimedOut = action => Publish("dialogBlocking", new { action, dialogs = DialogWindows.OpenTitles(_pid) });
        _server.CallerSeen = caller =>
        {
            InstanceRegistry.Write(_pid, _solutionPath, caller);
            CallerSeen?.Invoke(caller);
        };

        BridgeControl.Attach(_server, _pid, pipeName, () => _solutionPath);
        BridgeControl.Start();

        _solutionEvents = _dte.Events.SolutionEvents;
#pragma warning disable VSTHRD010 // DTE solution events are raised on the UI thread.
        _solutionEvents.Opened += OnSolutionOpened;
        _solutionEvents.AfterClosing += OnSolutionAfterClosing;
#pragma warning restore VSTHRD010

        // Events pipe (phase 5): build, debugger and document events are pushed to subscribed clients.
        _eventServer = new EventServer(InstanceRegistry.EventPipeNameFor(_pid), _pid, _events, new DebugBridgeLogger());
        _eventServer.Start();
        _buildEvents = _dte.Events.BuildEvents;
        _debuggerEvents = _dte.Events.DebuggerEvents;
        _documentEvents = _dte.Events.DocumentEvents;
#pragma warning disable VSTHRD010 // DTE events are raised on the UI thread.
        _buildEvents.OnBuildBegin += OnBuildBegin;
        _buildEvents.OnBuildDone += OnBuildDone;
        _buildEvents.OnBuildProjConfigBegin += OnProjectBuildBegin;
        _buildEvents.OnBuildProjConfigDone += OnProjectBuildDone;
        _debuggerEvents.OnEnterBreakMode += OnEnterBreakMode;
        _debuggerEvents.OnEnterRunMode += OnEnterRunMode;
        _debuggerEvents.OnContextChanged += OnContextChanged;
        _documentEvents.DocumentSaved += OnDocumentSaved;
        _documentEvents.DocumentOpened += OnDocumentOpened;
        _documentEvents.DocumentClosing += OnDocumentClosing;
#pragma warning restore VSTHRD010

        var pid = _pid;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => InstanceRegistry.Remove(pid);
        _watchdog = new System.Threading.Timer(_ => Watchdog(), null, WatchdogInterval, WatchdogInterval);
    }

    private void Watchdog()
    {
        try
        {
            if (BridgeControl.UserStopped)
            {
                return;
            }

            _ = PingUiAsync();

            if (_server is { IsRunning: false })
            {
                _server.Start();
            }

            _eventServer?.EnsureRunning();

            InstanceRegistry.Write(_pid, _solutionPath, _server?.LastCaller);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[IdeBridge] Watchdog error: {ex}");
        }
    }

    // Posts a no-op to the UI thread. An answer in time keeps the UI marked responsive; no answer for UiHungAfter marks it hung.
    // The ping stays in flight until the UI thread answers, so a hung UI does not pile up queued pings.
    private Task PingUiAsync()
    {
        if (Interlocked.CompareExchange(ref _uiPingInFlight, 1, 0) != 0)
        {
            MarkHungIfOverdue();
            return Task.CompletedTask;
        }

        var answer = _runOnMainThread(() => (object)DateTime.UtcNow);
        _ = answer.ContinueWith(_ => Interlocked.Exchange(ref _uiPingInFlight, 0), TaskScheduler.Default);
        return Task.WhenAny(answer, Task.Delay(UiPingTimeout)).ContinueWith(done =>
        {
            Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
            if (ReferenceEquals(done.Result, answer))
            {
                if (!_uiResponsive)
                {
                    BridgeLog.Write("INFO", $"Visual Studio UI thread answers again (pid {_pid}).");
                }

                _lastUiAnswerUtc = DateTime.UtcNow;
                _uiResponsive = true;
            }
            else
            {
                MarkHungIfOverdue();
            }
        }, TaskScheduler.Default);
    }

    private void MarkHungIfOverdue()
    {
        Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
        if (_uiResponsive && DateTime.UtcNow - _lastUiAnswerUtc > UiHungAfter)
        {
            _uiResponsive = false;
            BridgeLog.Write("WARN", $"Visual Studio UI thread has not answered for {UiHungAfter.TotalSeconds} s (pid {_pid}).");
        }
    }

    private void UpdateSolutionPath(string? solutionPath)
    {
        _solutionPath = NullIfEmpty(solutionPath);
        InstanceRegistry.Write(_pid, _solutionPath, _server?.LastCaller);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
