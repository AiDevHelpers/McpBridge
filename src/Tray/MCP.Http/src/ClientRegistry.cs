using System.Security.Cryptography;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Http;

/// <summary>A client registered through /register (dynamic client registration). The name is what the client said; it is not an identity.</summary>
public sealed record RegisteredClient(string ClientId, string ClientName, string[] RedirectUris, DateTime RegisteredUtc, bool AlwaysAllowed = false);

/// <summary>
/// The registered clients, kept in a protected file for this Windows user. Capped at <see cref="MaxClients"/>. An unreadable file
/// starts empty (fail closed): every client must register again.
/// </summary>
public sealed class ClientRegistry
{
    public const int MaxClients = 20;

    private readonly string _path;
    private readonly IStoreProtector _protector;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();
    private List<RegisteredClient> _clients;
    private readonly Dictionary<string, DateTime> _lastUsed = new(StringComparer.Ordinal);

    public ClientRegistry(string path, IStoreProtector protector, Func<DateTime> now)
    {
        _path = path;
        _protector = protector;
        _now = now;
        _clients = Load();
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _clients.Count;
            }
        }
    }

    public RegisteredClient? Find(string clientId)
    {
        lock (_lock)
        {
            return _clients.FirstOrDefault(c => c.ClientId == clientId);
        }
    }

    /// <summary>True when a client with this name (ignoring case) is already registered.</summary>
    public bool NameTaken(string clientName)
    {
        lock (_lock)
        {
            return _clients.Any(c => string.Equals(c.ClientName, clientName, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Records a new client. Returns null when the cap is reached.</summary>
    public RegisteredClient? Register(string clientName, string[] redirectUris)
    {
        lock (_lock)
        {
            if (_clients.Count >= MaxClients)
            {
                return null;
            }

            var client = new RegisteredClient(NewClientId(), clientName, redirectUris, _now());
            _clients.Add(client);
            Save();
            return client;
        }
    }

    /// <summary>Sets whether this client connects without asking. Saved with the record; revoking the client removes it.</summary>
    public void SetAlwaysAllowed(string clientId, bool alwaysAllowed)
    {
        lock (_lock)
        {
            var index = _clients.FindIndex(c => c.ClientId == clientId);
            if (index < 0)
            {
                return;
            }

            _clients[index] = _clients[index] with { AlwaysAllowed = alwaysAllowed };
            Save();
        }
    }

    /// <summary>Removes a client's record. Returns false when there was no such client.</summary>
    public bool Remove(string clientId)
    {
        lock (_lock)
        {
            var removed = _clients.RemoveAll(c => c.ClientId == clientId) > 0;
            _lastUsed.Remove(clientId);
            if (removed)
            {
                Save();
            }

            return removed;
        }
    }

    /// <summary>Notes that a client's token was used. Kept in memory: after a restart the list shows "never" until the next use.</summary>
    public void RecordUse(string clientId, DateTime whenUtc)
    {
        lock (_lock)
        {
            _lastUsed[clientId] = whenUtc;
        }
    }

    /// <summary>The registered clients with their last use, for the tray list.</summary>
    public IReadOnlyList<ClientSummary> Snapshot()
    {
        lock (_lock)
        {
            return _clients
                .Select(c => new ClientSummary(c.ClientId, c.ClientName, c.RegisteredUtc, _lastUsed.TryGetValue(c.ClientId, out var used) ? used : null))
                .ToList();
        }
    }

    private static string NewClientId() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private List<RegisteredClient> Load()
    {
        if (!File.Exists(_path))
        {
            return new List<RegisteredClient>();
        }

        try
        {
            var clear = _protector.Unprotect(File.ReadAllBytes(_path));
            return JsonSerializer.Deserialize<StoreFile>(clear)?.Clients ?? new List<RegisteredClient>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or System.Security.Cryptography.CryptographicException or UnauthorizedAccessException)
        {
            return new List<RegisteredClient>();
        }
    }

    private void Save()
    {
        var clear = JsonSerializer.SerializeToUtf8Bytes(new StoreFile { Clients = _clients });
        var protectedBytes = _protector.Protect(clear);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, protectedBytes);
        // Windows can refuse the rename for a moment while a scanner or indexer holds the new file; retry briefly.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, _path, overwrite: true);
                return;
            }
            catch (UnauthorizedAccessException) when (attempt < 10)
            {
                Thread.Sleep(50);
            }
        }
    }

    private sealed class StoreFile
    {
        public List<RegisteredClient> Clients { get; set; } = new();
    }
}
