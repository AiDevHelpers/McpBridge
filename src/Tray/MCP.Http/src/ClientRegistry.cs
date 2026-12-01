using System.Security.Cryptography;
using System.Text.Json;

namespace AiDevHelpers.MCP.Http;

/// <summary>A client registered through /register (dynamic client registration). The name is what the client said; it is not an identity.</summary>
public sealed record RegisteredClient(string ClientId, string ClientName, string[] RedirectUris, DateTime RegisteredUtc);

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
        File.Move(temp, _path, overwrite: true);
    }

    private sealed class StoreFile
    {
        public List<RegisteredClient> Clients { get; set; } = new();
    }
}
