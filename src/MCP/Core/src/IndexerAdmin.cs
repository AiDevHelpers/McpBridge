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

        // From memory only. The copies of a solution in several worktrees are one row under the main checkout's path,
        // showing what needs attention first and then the main copy's numbers.
        var solutions = coordinator.Progress
            .GroupBy(p => IndexLocator.MainEquivalent(p.Solution), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var shown = g.OrderByDescending(p => Attention(p.State)).ThenByDescending(p => string.Equals(p.Solution, g.Key, StringComparison.OrdinalIgnoreCase)).First();
                var layer = shown.State == SolutionState.Done ? nameof(IndexLayer.L2) : nameof(IndexLayer.None);
                return new IndexerSolutionStatus(g.Key, layer, shown.FilesIndexed, shown.FilesTotal, shown.State.ToString());
            })
            .ToList();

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
                var copy = string.IsNullOrWhiteSpace(solution) ? null : coordinator.Solutions.FirstOrDefault(s => SameSolution(s, solution));
                if (copy is null)
                {
                    return IndexerAdminWire.EncodeAck(false);
                }

                // A pass may hold the indexer for minutes and this pipe serves one request at a time: acknowledge, then run.
                await Task.Yield();
                _ = coordinator.ReindexAsync(copy);
                return IndexerAdminWire.EncodeAck(true);
        }
    }

    private static bool SameSolution(string known, string asked) =>
        string.Equals(known, asked, StringComparison.OrdinalIgnoreCase)
        || string.Equals(IndexLocator.MainEquivalent(known), asked, StringComparison.OrdinalIgnoreCase);

    private static int Attention(SolutionState state) => state switch
    {
        SolutionState.Indexing => 4,
        SolutionState.Failed => 3,
        SolutionState.Queued => 2,
        SolutionState.Waiting => 1,
        _ => 0,
    };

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
