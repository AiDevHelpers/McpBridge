using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AiDevHelpers.Helpers.CodeIndexHelper;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// The tray's view of the background indexer, and its pause, resume and re-index. Answers one request line at a time; the pipe is the
/// signed-in user's only (its ACL). With no indexer (no roots configured) the status says so and every command is refused.
/// </summary>
internal sealed class IndexerAdmin
{
    private readonly Func<IndexCoordinator?> _coordinator;
    private readonly object _gate = new();
    private IndexCoordinator? _watched;
    private string? _lastError;

    public IndexerAdmin(Func<IndexCoordinator?> coordinator) => _coordinator = coordinator;

    public IndexerStatus Status()
    {
        var coordinator = Current();
        if (coordinator is null)
        {
            return new IndexerStatus(Environment.ProcessId, false, false, [], 0, null, null, []);
        }

        var solutions = new List<IndexerSolutionStatus>();
        foreach (var solution in coordinator.Solutions.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var completeness = coordinator.Completeness(solution);
                solutions.Add(new IndexerSolutionStatus(solution, completeness.Layer.ToString(), completeness.FilesIndexed, completeness.FilesTotal));
            }
            catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
            {
                solutions.Add(new IndexerSolutionStatus(solution, nameof(IndexLayer.None), 0, 0));
            }
        }

        string? error;
        lock (_gate)
        {
            error = _lastError;
        }

        return new IndexerStatus(Environment.ProcessId, true, coordinator.IsPaused, coordinator.Roots.ToList(), coordinator.PendingCount, coordinator.IsBusy ? "indexing" : null, error, solutions);
    }

    /// <summary>Answers one request line. Unknown or unreadable lines get no answer (null), which the tray reads as a failure.</summary>
    public async Task<string?> AnswerAsync(string line)
    {
        var kind = IndexerAdminWire.KindOf(line);
        if (kind is null)
        {
            return null;
        }

        if (kind == IndexerAdminWire.StatusKind)
        {
            return IndexerAdminWire.EncodeStatusReply(Status());
        }

        var coordinator = Current();
        if (coordinator is null)
        {
            return IndexerAdminWire.EncodeAck(false);
        }

        switch (kind)
        {
            case IndexerAdminWire.PauseKind:
                coordinator.Pause();
                return IndexerAdminWire.EncodeAck(true);
            case IndexerAdminWire.ResumeKind:
                coordinator.Resume();
                return IndexerAdminWire.EncodeAck(true);
            default:
                var solution = IndexerAdminWire.DecodeSolution(line);
                var run = string.IsNullOrWhiteSpace(solution) ? null : await coordinator.ReindexAsync(solution).ConfigureAwait(false);
                return IndexerAdminWire.EncodeAck(run is not null);
        }
    }

    /// <summary>Serves one request per connection until cancelled. A pipe that cannot be created leaves the tray without a page for this process.</summary>
    public async Task RunAsync(string pipeName, CancellationToken ct)
    {
        var pipe = Create(pipeName);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
                    using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    var reply = line is null ? null : await AnswerAsync(line).ConfigureAwait(false);
                    if (reply is not null)
                    {
                        await writer.WriteLineAsync(reply).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // This connection gets no answer; the tray treats that as a failure.
                }
                finally
                {
                    if (pipe.IsConnected)
                    {
                        pipe.Disconnect();
                    }
                }
            }
        }
        finally
        {
            pipe.Dispose();
        }
    }

    private IndexCoordinator? Current()
    {
        var coordinator = _coordinator();
        if (coordinator is null)
        {
            return null;
        }

        lock (_gate)
        {
            if (!ReferenceEquals(_watched, coordinator))
            {
                _watched = coordinator;
                coordinator.Changed += OnChanged;
            }
        }

        return coordinator;
    }

    private void OnChanged(IndexEvent change)
    {
        if (change.Kind != IndexEventKind.Error)
        {
            return;
        }

        lock (_gate)
        {
            _lastError = change.Message;
        }
    }

    private static NamedPipeServerStream Create(string pipeName)
    {
        var user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException(Strings.Get("IndexerPipeNoUser"));
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity: security);
    }
}
