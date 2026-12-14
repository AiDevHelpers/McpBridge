using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiDevHelpers.MCP.Http;

/// <summary>The tokens issued for one approved grant, returned once. Only their hashes are stored.</summary>
public sealed record IssuedTokens(string GrantId, string AccessToken, string RefreshToken, DateTimeOffset AccessExpiresAt);

/// <summary>What a valid access token belongs to.</summary>
public sealed record GrantInfo(string GrantId, string ClientId, string Resource);

/// <summary>
/// Issues, verifies, rotates and revokes the bearer tokens for approved clients. Access tokens last one hour,
/// refresh tokens thirty days and rotate on each use. Replaying a spent refresh token revokes its grant.
/// Stored as SHA-256 hashes inside a protected file. If the file cannot be read, the store starts empty (fail closed).
/// </summary>
public sealed class ClientTokenStore
{
    private static readonly TimeSpan AccessLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);
    private const int MaxSpentRefreshHashes = 20;

    private readonly string _path;
    private readonly IStoreProtector _protector;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private List<Grant> _grants = new();

    public ClientTokenStore(string path, IStoreProtector protector, Func<DateTimeOffset> clock)
    {
        _path = path;
        _protector = protector;
        _clock = clock;
        _grants = Load();
    }

    /// <summary>Starts a grant for an approved client and returns its first tokens.</summary>
    public IssuedTokens Issue(string clientId, string resource)
    {
        lock (_lock)
        {
            var grant = new Grant { Id = NewToken(16), ClientId = clientId, Resource = resource };
            _grants.Add(grant);
            var tokens = Rotate(grant);
            Save();
            return tokens;
        }
    }

    /// <summary>True when the access token is current, unexpired and its grant is not revoked.</summary>
    public bool TryVerifyAccess(string accessToken, out GrantInfo? grant)
    {
        lock (_lock)
        {
            var hash = Hash(accessToken);
            var now = _clock();
            var match = _grants.FirstOrDefault(g => !g.Revoked && g.AccessHash == hash && now < g.AccessExpiresAt);
            grant = match is null ? null : new GrantInfo(match.Id, match.ClientId, match.Resource);
            return match is not null;
        }
    }

    /// <summary>Exchanges a current refresh token for a new pair. Returns null when it is unknown, expired or revoked.
    /// Presenting a spent refresh token revokes the whole grant.</summary>
    public IssuedTokens? Refresh(string refreshToken)
    {
        lock (_lock)
        {
            var hash = Hash(refreshToken);
            var now = _clock();

            var current = _grants.FirstOrDefault(g => !g.Revoked && g.RefreshHash == hash);
            if (current is not null)
            {
                if (now >= current.RefreshExpiresAt)
                {
                    return null;
                }

                current.SpentRefreshHashes.Add(hash);
                if (current.SpentRefreshHashes.Count > MaxSpentRefreshHashes)
                {
                    current.SpentRefreshHashes.RemoveAt(0);
                }

                var tokens = Rotate(current);
                Save();
                return tokens;
            }

            var replayed = _grants.FirstOrDefault(g => !g.Revoked && g.SpentRefreshHashes.Contains(hash));
            if (replayed is not null)
            {
                RevokeGrant(replayed);
                Save();
            }

            return null;
        }
    }

    /// <summary>Revokes every live grant of a client. Returns true when at least one was live.</summary>
    public bool RevokeClient(string clientId)
    {
        lock (_lock)
        {
            var live = _grants.Where(g => !g.Revoked && g.ClientId == clientId).ToList();
            foreach (var grant in live)
            {
                RevokeGrant(grant);
            }

            if (live.Count > 0)
            {
                Save();
            }

            return live.Count > 0;
        }
    }

    /// <summary>Revokes a grant: its tokens stop working at once and cannot be refreshed.</summary>
    public void Revoke(string grantId)
    {
        lock (_lock)
        {
            var grant = _grants.FirstOrDefault(g => g.Id == grantId);
            if (grant is not null)
            {
                RevokeGrant(grant);
                Save();
            }
        }
    }

    private IssuedTokens Rotate(Grant grant)
    {
        var now = _clock();
        var access = NewToken(32);
        var refresh = NewToken(32);
        grant.AccessHash = Hash(access);
        grant.AccessExpiresAt = now + AccessLifetime;
        grant.RefreshHash = Hash(refresh);
        grant.RefreshExpiresAt = now + RefreshLifetime;
        return new IssuedTokens(grant.Id, access, refresh, grant.AccessExpiresAt);
    }

    private static void RevokeGrant(Grant grant)
    {
        grant.Revoked = true;
        grant.AccessHash = null;
        grant.RefreshHash = null;
        grant.SpentRefreshHashes.Clear();
    }

    private static string NewToken(int bytes) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Hash(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private List<Grant> Load()
    {
        if (!File.Exists(_path))
        {
            return new List<Grant>();
        }

        try
        {
            var clear = _protector.Unprotect(File.ReadAllBytes(_path));
            return JsonSerializer.Deserialize<StoreFile>(clear)?.Grants ?? new List<Grant>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or CryptographicException or UnauthorizedAccessException)
        {
            return new List<Grant>();
        }
    }

    private void Save()
    {
        var clear = JsonSerializer.SerializeToUtf8Bytes(new StoreFile { Grants = _grants });
        var protectedBytes = _protector.Protect(clear);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, protectedBytes);
        // Another process (a reader, an indexer or a scanner) can hold the store file for a moment; Windows refuses the
        // replace until it lets go, so wait briefly rather than fail the grant.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, _path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 40)
            {
                Thread.Sleep(25);
            }
        }
    }

    private sealed class StoreFile
    {
        public List<Grant> Grants { get; set; } = new();
    }

    private sealed class Grant
    {
        public string Id { get; set; } = "";
        public string ClientId { get; set; } = "";
        public string Resource { get; set; } = "";
        public string? AccessHash { get; set; }
        public DateTimeOffset AccessExpiresAt { get; set; }
        public string? RefreshHash { get; set; }
        public DateTimeOffset RefreshExpiresAt { get; set; }
        public List<string> SpentRefreshHashes { get; set; } = new();
        public bool Revoked { get; set; }
    }
}
