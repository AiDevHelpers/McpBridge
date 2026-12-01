using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Http;

/// <summary>The channel to the person for a connection approval. A null reply, or none in time, means no.</summary>
public interface IClientConnectChannel
{
    Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct);
}

/// <summary>
/// Asks the person, through the channel, whether one client may connect. Only an exact yes is accepted: the nonce and digest must
/// echo this request, the reply must not be replayed, and the request must not have expired. One prompt is shown at a time; at most
/// <see cref="MaxPendingApprovals"/> requests may wait for it, and a registered-client cap is checked before the prompt. Every other
/// outcome (no channel, a timeout, an error, a refusal) denies (fail closed).
/// </summary>
public sealed class ClientConnectApprover
{
    public const int MaxRegisteredClients = 20;
    public const int MaxPendingApprovals = 5;
    public static readonly TimeSpan PromptLimit = TimeSpan.FromSeconds(30);

    private readonly IClientConnectChannel? _channel;
    private readonly Func<DateTime> _now;
    private readonly TimeSpan _wait;
    private readonly SemaphoreSlim _prompt = new(1, 1);
    private readonly HashSet<string> _consumedNonces = new(StringComparer.Ordinal);
    private readonly object _lock = new();
    private int _pending;

    public ClientConnectApprover(IClientConnectChannel? channel, Func<DateTime> now, TimeSpan? wait = null)
    {
        _channel = channel;
        _now = now;
        _wait = wait ?? PromptLimit;
    }

    /// <summary>Requests waiting for the prompt, including the one being asked.</summary>
    public int PendingCount
    {
        get
        {
            lock (_lock)
            {
                return _pending;
            }
        }
    }

    /// <summary>True only for an exact yes to this connection. Every other outcome is false.</summary>
    public async Task<bool> ApproveAsync(string clientName, string redirectUri, string digest, int registeredClientCount, CancellationToken ct) =>
        (await ApproveDecisionAsync(clientName, redirectUri, digest, registeredClientCount, ct).ConfigureAwait(false)).Approved;

    /// <summary>
    /// The person's decision for this connection. Approved is true only for an exact yes; AlwaysAllow is true only with an approval
    /// that asked for it. Every other outcome denies.
    /// </summary>
    public async Task<ClientConnectDecision> ApproveDecisionAsync(string clientName, string redirectUri, string digest, int registeredClientCount, CancellationToken ct)
    {
        if (_channel is null || registeredClientCount >= MaxRegisteredClients)
        {
            return new ClientConnectDecision(false);
        }

        lock (_lock)
        {
            if (_pending >= MaxPendingApprovals)
            {
                return new ClientConnectDecision(false);
            }

            _pending++;
        }

        try
        {
            var requested = _now();
            var request = new ClientConnectRequest(NewNonce(), clientName, redirectUri, digest, requested, requested + PromptLimit);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(_wait);

            await _prompt.WaitAsync(limit.Token).ConfigureAwait(false);
            try
            {
                var reply = await _channel.RequestAsync(request, limit.Token).ConfigureAwait(false);
                var approved = Accepts(request, reply);
                return new ClientConnectDecision(approved, approved && reply!.AlwaysAllow);
            }
            finally
            {
                _prompt.Release();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new ClientConnectDecision(false);
        }
        finally
        {
            lock (_lock)
            {
                _pending--;
            }
        }
    }

    private bool Accepts(ClientConnectRequest request, ClientConnectReply? reply)
    {
        if (reply is null || !reply.Approved || _now() > request.ExpiresUtc)
        {
            return false;
        }

        if (!SameText(reply.Nonce, request.Nonce) || !SameText(reply.Digest, request.Digest))
        {
            return false;
        }

        lock (_lock)
        {
            return _consumedNonces.Add(reply.Nonce);
        }
    }

    private static string NewNonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private static bool SameText(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a);
        var y = Encoding.UTF8.GetBytes(b);
        return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
    }
}

/// <summary>The MCP side of the approval pipe for a connect request: connects, sends one line, reads one line. No pipe is no approval.</summary>
public sealed class NamedPipeClientConnectChannel(string pipeName) : IClientConnectChannel
{
    public async Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(ct).ConfigureAwait(false);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        await writer.WriteLineAsync(ClientConnectWire.Encode(request)).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        return line is null ? null : ClientConnectWire.DecodeReply(line);
    }
}

/// <summary>Redirects for the outcomes the client must see, carrying the client's state back unchanged.</summary>
public static class OAuthRedirects
{
    public static string Denied(string redirectUri, string state) =>
        redirectUri + "?error=access_denied&state=" + Uri.EscapeDataString(state);
}
