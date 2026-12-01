using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Http;

/// <summary>
/// The tray's view of the registered clients, and the revoke. Listing and revoking happen here, in the process that holds the tokens,
/// so a revoke takes effect on the next request. The pipe is the signed-in user's only (its ACL).
/// </summary>
public sealed class ClientAdmin(ClientRegistry registry, ClientTokenStore tokens)
{
    public IReadOnlyList<ClientSummary> List() => registry.Snapshot();

    /// <summary>Removes the client's record and revokes its tokens. Returns false when there was nothing to revoke.</summary>
    public bool Revoke(string clientId)
    {
        var removed = registry.Remove(clientId);
        var revoked = tokens.RevokeClient(clientId);
        return removed || revoked;
    }

    /// <summary>Answers one request line. Unknown or unreadable lines get no answer (null), which the tray reads as a failure.</summary>
    public string? Answer(string line) => ClientAdminWire.KindOf(line) switch
    {
        ClientAdminWire.ListKind => ClientAdminWire.EncodeListReply(List()),
        ClientAdminWire.RevokeKind => ClientAdminWire.EncodeRevokeReply(
            ClientAdminWire.DecodeRevokeRequest(line) is { } clientId && Revoke(clientId)),
        _ => null,
    };

    /// <summary>Serves one request per connection until cancelled. The first instance owns the name.</summary>
    public async Task RunAsync(string pipeName, CancellationToken ct)
    {
        var pipe = Create(pipeName, firstInstance: true);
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
                    var reply = line is null ? null : Answer(line);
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
                    pipe.Disconnect();
                }
            }
        }
        finally
        {
            pipe.Dispose();
        }
    }

    private static NamedPipeServerStream Create(string pipeName, bool firstInstance)
    {
        var user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("No user SID for the client admin pipe.");
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        var options = PipeOptions.Asynchronous;
        if (firstInstance)
        {
            options |= PipeOptions.FirstPipeInstance;
        }

        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            options,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity: security);
    }
}
