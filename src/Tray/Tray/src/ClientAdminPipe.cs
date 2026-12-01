using System.IO;
using System.IO.Pipes;
using System.Text;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.Tray;

/// <summary>
/// The tray's side of the client admin pipe: asks the MCP server for the client list and for a revoke. Each call gives up after a few
/// seconds. No server means the list is unavailable (null) and a revoke is not done (false).
/// </summary>
public static class ClientAdminPipe
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    public static async Task<IReadOnlyList<ClientSummary>?> ListAsync(string pipeName, CancellationToken ct)
    {
        var line = await ExchangeAsync(pipeName, ClientAdminWire.EncodeListRequest(), ct);
        return line is null ? null : ClientAdminWire.DecodeListReply(line);
    }

    public static async Task<bool> RevokeAsync(string pipeName, string clientId, CancellationToken ct)
    {
        var line = await ExchangeAsync(pipeName, ClientAdminWire.EncodeRevokeRequest(clientId), ct);
        return line is not null && ClientAdminWire.DecodeRevokeReply(line);
    }

    private static async Task<string?> ExchangeAsync(string pipeName, string request, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(limit.Token);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync(request);
            return await reader.ReadLineAsync(limit.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
