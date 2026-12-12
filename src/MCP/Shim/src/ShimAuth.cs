using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;

namespace AiDevHelpers.MCP.Shim;

/// <summary>The tokens the shim keeps for its approved client.</summary>
public sealed record StoredTokens(string ClientId, string AccessToken, string RefreshToken, DateTimeOffset AccessExpiresUtc);

/// <summary>Encrypts the vault file at rest. The real one is DPAPI for this Windows user.</summary>
public interface IVaultProtector
{
    byte[] Protect(byte[] data);

    byte[] Unprotect(byte[] data);
}

public static class Pkce
{
    public static string NewVerifier() => Base64Url(RandomNumberGenerator.GetBytes(48));

    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>The shim's token file. A missing or unreadable file loads as nothing (the shim signs in again).</summary>
public sealed class TokenVault(string path, IVaultProtector protector)
{
    /// <summary>The lock file that serializes token use across shim processes.</summary>
    public string LockPath => path + ".lock";

    /// <summary>The token file this vault reads and writes.</summary>
    public string FilePath => path;

    public StoredTokens? Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(protector.Unprotect(File.ReadAllBytes(path)));
            var root = doc.RootElement;
            return new StoredTokens(
                root.GetProperty("clientId").GetString()!,
                root.GetProperty("accessToken").GetString()!,
                root.GetProperty("refreshToken").GetString()!,
                DateTimeOffset.Parse(root.GetProperty("accessExpiresUtc").GetString()!, null, System.Globalization.DateTimeStyles.RoundtripKind));
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or CryptographicException or UnauthorizedAccessException or NullReferenceException)
        {
            return null;
        }
    }

    /// <summary>Removes the token file. A file that is already gone is fine.</summary>
    public void Delete()
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing to clear if it cannot be removed; the next sign-in replaces it.
        }
    }

    public void Save(StoredTokens tokens)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            clientId = tokens.ClientId,
            accessToken = tokens.AccessToken,
            refreshToken = tokens.RefreshToken,
            accessExpiresUtc = tokens.AccessExpiresUtc.UtcDateTime,
        });
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, protector.Protect(json));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>
/// One token file per calling client. The client is its parent program plus the name it sends in initialize, so a program the person never
/// approved cannot use another client's tokens: it gets an empty vault and has to sign in, with its own prompt in the tray.
/// </summary>
public sealed class ClientVaults(string folder, IVaultProtector protector, string parentExe)
{
    public TokenVault For(string? callerName) => VaultFor(parentExe, callerName);

    /// <summary>Records the program path this name was last approved from. A later path for the same name is asked for again in the tray.</summary>
    public void Remember(string? callerName)
    {
        var index = ReadIndex();
        index[(callerName ?? "").ToLowerInvariant()] = parentExe;
        Directory.CreateDirectory(folder);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(index));
    }

    /// <summary>The vault this name was approved under from a different program path, or null when there is none.</summary>
    public TokenVault? Prior(string? callerName)
    {
        if (!ReadIndex().TryGetValue((callerName ?? "").ToLowerInvariant(), out var oldParent)
            || string.Equals(oldParent, parentExe, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return VaultFor(oldParent, callerName);
    }

    private string IndexPath => Path.Combine(folder, "clients.json");

    private Dictionary<string, string> ReadIndex()
    {
        try
        {
            return File.Exists(IndexPath)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(IndexPath)) ?? new()
                : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private TokenVault VaultFor(string parent, string? callerName)
    {
        var identity = parent.ToLowerInvariant() + "|" + (callerName ?? "").ToLowerInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..32];
        return new TokenVault(Path.Combine(folder, "tokens-" + key + ".json"), protector);
    }
}

/// <summary>
/// Signs the shim in to the AiDevHelpers server the way a client does: register, then PKCE with the approval in the tray. The redirect is a
/// loopback listener on <see cref="CallbackPort"/>; the browser opens the server's authorize page. Refresh tokens are used before a new sign-in.
/// Diagnostics go to stderr: stdout carries the MCP messages.
/// </summary>
public sealed class ShimAuthorizer : ITokenSource
{
    public const int CallbackPort = 48717;
    private static readonly TimeSpan SignInLimit = TimeSpan.FromMinutes(2);

    private readonly HttpClient http;
    private readonly Uri server;
    private readonly ClientVaults? _vaults;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Func<Uri, bool> _openBrowser;
    private TokenVault vault;
    private StoredTokens? _tokens;

    /// <summary>One shared vault, for a caller that is already known to be the approved client.</summary>
    public ShimAuthorizer(HttpClient http, Uri server, TokenVault vault, Func<Uri, bool>? openBrowser = null)
    {
        this.http = http;
        this.server = server;
        this.vault = vault;
        _openBrowser = openBrowser ?? OpenInBrowser;
        _tokens = vault.Load();
    }

    /// <summary>A vault per calling client. Until <see cref="UseCaller"/> names it, no client's tokens are in use.</summary>
    public ShimAuthorizer(HttpClient http, Uri server, ClientVaults vaults, Func<Uri, bool>? openBrowser = null)
        : this(http, server, vaults.For(null), openBrowser) => _vaults = vaults;

    /// <summary>Switches to the vault of the client that sent initialize. Its tokens, if any, replace the ones in use.</summary>
    public void UseCaller(string? callerName)
    {
        if (_vaults is null)
        {
            return;
        }

        vault = _vaults.For(callerName);
        _tokens = vault.Load();
        ShimLog.Write($"caller name={callerName ?? "(none)"} vault={vault.FilePath} token={(string.IsNullOrEmpty(_tokens?.AccessToken) ? "none" : "loaded fp=" + ShimLog.Fingerprint(_tokens.AccessToken))}");
    }

    private Uri RedirectUri => new($"http://127.0.0.1:{CallbackPort}/callback");

    public async Task<string?> AccessTokenAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await using var vaultLock = await AcquireVaultLockAsync(vault.LockPath, ct);
            AdoptNewerVaultTokens();
            // Add the margin to now, not subtract it from the expiry: a cleared record expires at MinValue, and subtracting would throw.
            if (_tokens is not null && DateTimeOffset.UtcNow.AddMinutes(1) < _tokens.AccessExpiresUtc)
            {
                return _tokens.AccessToken;
            }

            return _tokens is not null && await RefreshAsync(ct) ? _tokens.AccessToken : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Takes the vault's lock file. Only one shim process holds it at a time (the file is opened with no sharing); the others wait and
    /// then read the tokens the holder saved. Disposing releases it.
    /// </summary>
    private static async Task<FileStream> AcquireVaultLockAsync(string lockPath, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException)
            {
                await Task.Delay(25, ct);
            }
        }
    }

    /// <summary>
    /// Another shim process may have refreshed the shared token file since this one loaded it. The refresh token is single-use, so this
    /// shim adopts the file's tokens when they differ from its own, rather than presenting a spent refresh token.
    /// </summary>
    private void AdoptNewerVaultTokens()
    {
        var stored = vault.Load();
        if (stored is not null && (_tokens is null || stored.RefreshToken != _tokens.RefreshToken))
        {
            _tokens = stored;
        }
    }

    /// <summary>The name the approval shows for a calling client: Claude Code for claude-code, the client's own name otherwise.</summary>
    public static string DisplayName(string? callerName) => callerName switch
    {
        null or "" => "AI client",
        "claude-code" => "Claude Code",
        _ => callerName,
    };

    public async Task<bool> ReauthorizeAsync(string? callerName, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await using (var vaultLock = await AcquireVaultLockAsync(vault.LockPath, ct))
            {
                AdoptNewerVaultTokens();
                if (_tokens is not null && await RefreshAsync(ct))
                {
                    return true;
                }
            }

            // One sign-in at a time per vault. The vault lock is not held while waiting for the person's approval, so other shims
            // on this vault are not blocked behind it; a shim that waited finds the tokens the first one saved and uses them.
            await using var signInLock = await AcquireVaultLockAsync(vault.LockPath + ".signin", ct);
            var saved = vault.Load();
            if (saved is not null && !string.IsNullOrEmpty(saved.AccessToken) && DateTimeOffset.UtcNow.AddMinutes(1) < saved.AccessExpiresUtc)
            {
                _tokens = saved;
                return true;
            }

            // The program moved (a new version folder): its approval is the one saved under the old path, and this approval moves it.
            var prior = _vaults?.Prior(callerName);

            // The stored client is reused, so a refused approval never adds a registration.
            // A cleared record has no client id: revoking deletes the registration, so the old id no longer exists. Register again.
            // A record with no refresh token is a cleared one, whatever client id it still carries: that registration may be gone.
            var known = new[] { saved, _tokens, prior?.Load() }
                .Where(t => t is not null && !string.IsNullOrEmpty(t.RefreshToken))
                .Select(t => t!.ClientId)
                .FirstOrDefault(id => !string.IsNullOrEmpty(id));
            var clientId = known ?? await RegisterAsync(DisplayName(callerName), ct);
            var fresh = clientId is null ? null : await SignInAsync(clientId, ct);
            if (fresh is null)
            {
                ShimLog.Write($"reauthorize refused name={DisplayName(callerName)} vault={vault.FilePath}");
                return false;
            }

            ShimLog.Write($"reauthorize approved name={DisplayName(callerName)} fp={ShimLog.Fingerprint(fresh.AccessToken)} vault={vault.FilePath}");
            await using (var vaultLock = await AcquireVaultLockAsync(vault.LockPath, ct))
            {
                _tokens = fresh;
                vault.Save(fresh);
            }

            if (_vaults is not null)
            {
                var old = _vaults.Prior(callerName);
                if (old is not null && File.Exists(old.FilePath))
                {
                    File.Delete(old.FilePath);
                }

                _vaults.Remember(callerName);
            }

            return true;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<string?> RegisterAsync(string name, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { client_name = name, redirect_uris = new[] { RedirectUri.AbsoluteUri } });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri(server, "/register"), content, ct);
        if (!response.IsSuccessStatusCode)
        {
            Console.Error.WriteLine($"AiDevHelpers shim: registration refused ({(int)response.StatusCode}).");
            return null;
        }

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("client_id").GetString();
    }

    private async Task<StoredTokens?> SignInAsync(string clientId, CancellationToken ct)
    {
        var verifier = Pkce.NewVerifier();
        var state = Pkce.NewVerifier();
        var authorize = new UriBuilder(new Uri(server, "/authorize"));
        authorize.Query = string.Join("&",
            "response_type=code",
            "client_id=" + Uri.EscapeDataString(clientId),
            "redirect_uri=" + Uri.EscapeDataString(RedirectUri.AbsoluteUri),
            "state=" + Uri.EscapeDataString(state),
            "code_challenge=" + Uri.EscapeDataString(Pkce.Challenge(verifier)),
            "code_challenge_method=S256",
            "resource=" + Uri.EscapeDataString(new Uri(server, "/mcp").AbsoluteUri));

        var listener = new TcpListener(IPAddress.Loopback, CallbackPort);
        listener.Start();
        try
        {
            if (!_openBrowser(authorize.Uri))
            {
                Console.Error.WriteLine("AiDevHelpers shim: could not open the browser for the sign-in.");
                return null;
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(SignInLimit);
            var query = await ReadCallbackAsync(listener, limit.Token);
            if (query is null || query["state"] != state || query["code"] is not { } code)
            {
                Console.Error.WriteLine("AiDevHelpers shim: the sign-in was not approved.");
                return null;
            }

            return await ExchangeCodeAsync(clientId, code, verifier, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Console.Error.WriteLine("AiDevHelpers shim: the sign-in timed out; allow it in the tray and try again.");
            return null;
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>Waits for the browser's redirect to the loopback port, answers it, and returns its query string.</summary>
    private static async Task<System.Collections.Specialized.NameValueCollection?> ReadCallbackAsync(TcpListener listener, CancellationToken ct)
    {
        using var client = await listener.AcceptTcpClientAsync(ct);
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
        var requestLine = await reader.ReadLineAsync(ct) ?? "";
        var target = requestLine.Split(' ').ElementAtOrDefault(1) ?? "";
        var body = "<html><body><p>You can close this window.</p></body></html>";
        var reply = $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
        var bytes = Encoding.UTF8.GetBytes(reply);
        await stream.WriteAsync(bytes, ct);
        if (!target.StartsWith("/callback?", StringComparison.Ordinal))
        {
            return null;
        }

        return HttpUtility.ParseQueryString(target["/callback?".Length..]);
    }

    private async Task<StoredTokens?> ExchangeCodeAsync(string clientId, string code, string verifier, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri.AbsoluteUri,
            ["resource"] = new Uri(server, "/mcp").AbsoluteUri,
        });
        using var response = await http.PostAsync(new Uri(server, "/token"), content, ct);
        return response.IsSuccessStatusCode ? ParseTokens(clientId, await response.Content.ReadAsStringAsync(ct)) : null;
    }

    private async Task<bool> RefreshAsync(CancellationToken ct)
    {
        if (_tokens is null)
        {
            return false;
        }

        if (string.IsNullOrEmpty(_tokens.RefreshToken))
        {
            return false;
        }

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = _tokens.RefreshToken,
        });
        using var response = await http.PostAsync(new Uri(server, "/token"), content, ct);
        if (!response.IsSuccessStatusCode)
        {
            ShimLog.Write($"refresh refused status={(int)response.StatusCode} vault={vault.FilePath}");
            if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                // The server rejects the grant: it was revoked, which also deleted the registration. Clear the client id and the tokens,
                // so the next sign-in registers again. The empty record also tells other shims on this vault.
                _tokens = new StoredTokens("", "", "", DateTimeOffset.MinValue);
                vault.Save(_tokens);
                ShimLog.Write($"cleared client and tokens after refused refresh vault={vault.FilePath}");
            }

            return false;
        }

        var fresh = ParseTokens(_tokens.ClientId, await response.Content.ReadAsStringAsync(ct));
        if (fresh is null)
        {
            return false;
        }

        _tokens = fresh;
        vault.Save(fresh);
        ShimLog.Write($"refreshed fp={ShimLog.Fingerprint(fresh.AccessToken)} vault={vault.FilePath}");
        return true;
    }

    private static StoredTokens? ParseTokens(string clientId, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var expiresIn = root.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
        return new StoredTokens(
            clientId,
            root.GetProperty("access_token").GetString()!,
            root.GetProperty("refresh_token").GetString()!,
            DateTimeOffset.UtcNow.AddSeconds(expiresIn));
    }

    private static bool OpenInBrowser(Uri url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
