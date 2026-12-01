using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.MCP.Http;

/// <summary>What an authorization code was issued for. Returned when the code is redeemed.</summary>
public sealed record AuthCodeGrant(string ClientId, string RedirectUri, string Resource);

/// <summary>
/// Issues and redeems single-use authorization codes for the PKCE (S256) flow. Codes last 60 seconds.
/// Only SHA-256 hashes of codes are held. A code is spent on the first redeem attempt, right or wrong.
/// </summary>
public sealed class AuthCodeStore
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromSeconds(60);

    private const int MinVerifierLength = 43;
    private const int MaxVerifierLength = 128;

    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _codes = new(StringComparer.Ordinal);

    public AuthCodeStore(Func<DateTimeOffset> clock) => _clock = clock;

    /// <summary>Issues a code bound to the client, redirect URI, challenge and resource. Returns null unless the method is S256.</summary>
    public string? Issue(string clientId, string redirectUri, string codeChallenge, string codeChallengeMethod, string resource)
    {
        if (codeChallengeMethod != "S256" || string.IsNullOrEmpty(codeChallenge))
        {
            return null;
        }

        lock (_lock)
        {
            Prune();
            var code = NewCode();
            _codes[Hash(code)] = new Entry(clientId, redirectUri, codeChallenge, resource, _clock() + CodeLifetime);
            return code;
        }
    }

    /// <summary>
    /// Spends the code and returns what it was bound to, or null when the code is unknown, expired, the verifier is wrong
    /// or the client, redirect URI or resource differ from the ones it was issued for.
    /// </summary>
    public AuthCodeGrant? Redeem(string code, string codeVerifier, string clientId, string redirectUri, string resource)
    {
        lock (_lock)
        {
            if (!_codes.Remove(Hash(code), out var entry))
            {
                return null;
            }

            if (_clock() >= entry.ExpiresAt)
            {
                return null;
            }

            if (!VerifierMatches(codeVerifier, entry.CodeChallenge))
            {
                return null;
            }

            if (entry.ClientId != clientId || entry.RedirectUri != redirectUri || entry.Resource != resource)
            {
                return null;
            }

            return new AuthCodeGrant(entry.ClientId, entry.RedirectUri, entry.Resource);
        }
    }

    private void Prune()
    {
        var now = _clock();
        foreach (var key in _codes.Where(p => now >= p.Value.ExpiresAt).Select(p => p.Key).ToList())
        {
            _codes.Remove(key);
        }
    }

    private static bool VerifierMatches(string verifier, string challenge)
    {
        if (verifier.Length < MinVerifierLength || verifier.Length > MaxVerifierLength)
        {
            return false;
        }

        foreach (var c in verifier)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~'))
            {
                return false;
            }
        }

        var computed = Encoding.ASCII.GetBytes(Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
        return CryptographicOperations.FixedTimeEquals(computed, Encoding.ASCII.GetBytes(challenge));
    }

    private static string NewCode() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Hash(string code) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record Entry(string ClientId, string RedirectUri, string CodeChallenge, string Resource, DateTimeOffset ExpiresAt);
}
