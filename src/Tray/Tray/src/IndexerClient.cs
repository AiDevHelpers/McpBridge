using System.IO;
using System.IO.Pipes;
using System.Text;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.Tray;

/// <summary>
/// The tray's side of the indexer admin pipes. Every MCP server process with an indexer serves one pipe named
/// <c>AiDevHelpers.Indexer.&lt;user sid&gt;.&lt;pid&gt;</c>; they are found by listing the pipe folder. A call gives up after a few seconds,
/// and a server that does not answer is left out of the status.
/// </summary>
public sealed class IndexerClient : IIndexerClient
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    public async Task<IReadOnlyList<IndexerStatus>> StatusAsync(CancellationToken ct)
    {
        var statuses = new List<IndexerStatus>();
        foreach (var pipe in PipeNames())
        {
            var line = await ExchangeAsync(pipe, IndexerAdminWire.EncodeRequest(IndexerAdminWire.StatusKind), ct).ConfigureAwait(false);
            if (line is not null && IndexerAdminWire.DecodeStatusReply(line) is { } status)
            {
                statuses.Add(status);
            }
        }

        return statuses;
    }

    public async Task<int> CommandAsync(string kind, string? solution, CancellationToken ct)
    {
        var acknowledged = 0;
        foreach (var pipe in PipeNames())
        {
            var line = await ExchangeAsync(pipe, IndexerAdminWire.EncodeRequest(kind, solution), ct).ConfigureAwait(false);
            if (line is not null && IndexerAdminWire.DecodeAck(line))
            {
                acknowledged++;
            }
        }

        return acknowledged;
    }

    /// <summary>The names of the indexer pipes of the signed-in user that exist now.</summary>
    internal static IReadOnlyList<string> PipeNames()
    {
        var prefix = IndexerAdminWire.UserPrefix();
        try
        {
            return Directory.GetFiles(@"\\.\pipe\")
                .Select(Path.GetFileName)
                .Where(name => name is not null && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(name => name!)
                .ToList();
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static async Task<string?> ExchangeAsync(string pipeName, string request, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(limit.Token).ConfigureAwait(false);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync(request).ConfigureAwait(false);
            return await reader.ReadLineAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
