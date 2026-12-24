using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>A vault failure. Its message names the secret at most, never a value or a passphrase.</summary>
public sealed class VaultException(string message) : Exception(message);

/// <summary>
/// The secrets store. Each secret is AES-GCM encrypted under a random 32-byte data key, which an <see cref="IKeyProtector"/> wraps
/// (<c>vault.key</c>); a secret may instead be encrypted under a key derived from a passphrase with PBKDF2-SHA256 (opt-in, per secret),
/// so it stays sealed until that passphrase is given. The secret's name and kind are bound into the ciphertext, so an entry moved to
/// another name does not decrypt. Files: <c>vault.key</c>, <c>vault.json</c> and <c>mode</c> (the protection mode last used).
/// Names are not secret; values and passphrases never appear in a file, an exception message or a name list.
/// The folder must be private to Administrators and SYSTEM (<see cref="AdminOnlyDirectory"/>); a caller that creates it applies that ACL first.
/// </summary>
public sealed partial class SecretVault
{
    private const int FormatVersion = 1;
    private const int Pbkdf2Iterations = 600_000;
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int SaltBytes = 16;
    private const int MinimumPassphraseLength = 8;
    private const string KindDataKey = "dek";
    private const string KindPassphrase = "pass";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _keyPath;
    private readonly string _dataPath;
    private readonly IKeyProtector _protector;
    private readonly object _gate = new();
    private byte[]? _dataKey;

    private SecretVault(string directory, IKeyProtector protector, ProtectionMode mode)
    {
        _keyPath = Path.Combine(directory, "vault.key");
        _dataPath = Path.Combine(directory, "vault.json");
        _protector = protector;
        Mode = mode;
    }

    /// <summary>The protection mode this vault runs under, for status output.</summary>
    public ProtectionMode Mode { get; }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$")]
    private static partial Regex NameRule();

    /// <summary>True when <paramref name="name"/> is a valid secret name: 1 to 64 letters, digits, '.', '_' or '-', starting with a letter or digit.</summary>
    public static bool IsValidName(string? name) => !string.IsNullOrEmpty(name) && NameRule().IsMatch(name);

    private sealed record Entry(string Kind, string? Salt, string Nonce, string Ct, string Tag);

    private sealed record Document(int Version, Dictionary<string, Entry> Entries);

    /// <summary>
    /// Opens the vault in <paramref name="directory"/>. Refused when the folder is not Administrators-only, when the machine once ran
    /// with a TPM and this protector is not one (no silent downgrade), or when the stored key was not wrapped on this machine.
    /// </summary>
    /// <param name="isAdminOnly">The ACL check; the default is <see cref="AdminOnlyDirectory.IsPrivate(string)"/>.</param>
    /// <param name="upgradeFrom">
    /// The protector that wrapped the key before, for moving an ACL-only vault to a TPM protector: the key is unwrapped with it, rewrapped
    /// with <paramref name="protector"/> and the TPM mode recorded. Used only when the vault was recorded as ACL-only and
    /// <paramref name="protector"/> is a TPM one; an interrupted upgrade (key already rewrapped) completes on the next open.
    /// </param>
    public static SecretVault Open(string directory, IKeyProtector protector, Func<string, bool>? isAdminOnly = null, IKeyProtector? upgradeFrom = null)
    {
        Directory.CreateDirectory(directory);
        if (!(isAdminOnly ?? AdminOnlyDirectory.IsPrivate)(directory))
            throw new VaultException("The vault folder is not restricted to administrators. Create it with the administrators-only ACL first.");

        var modePath = Path.Combine(directory, "mode");
        var recorded = ModeFile.Read(modePath);
        var decision = ModeResolver.Resolve(protector.Mode == ProtectionMode.Tpm, recorded, allowNoTpm: true);
        if (!decision.Ok)
            throw new VaultException(decision.Reason);

        var vault = new SecretVault(directory, protector, decision.Mode);
        if (upgradeFrom is not null && recorded == ProtectionMode.AclOnly && decision.Mode == ProtectionMode.Tpm)
            vault.LoadOrUpgradeDataKey(upgradeFrom);
        else
            vault.LoadDataKey();

        ModeFile.Write(modePath, decision.Mode);
        return vault;
    }

    public IReadOnlyList<string> Names()
    {
        lock (_gate)
            return ReadDocument().Entries.Keys.Order(StringComparer.Ordinal).ToList();
    }

    public bool Contains(string name)
    {
        CheckName(name);
        lock (_gate)
            return ReadDocument().Entries.ContainsKey(name);
    }

    public bool RequiresPassphrase(string name)
    {
        CheckName(name);
        lock (_gate)
            return ReadDocument().Entries.TryGetValue(name, out var entry) && entry.Kind == KindPassphrase;
    }

    /// <summary>Stores or replaces a secret. With a passphrase the secret is sealed under it and needs it to be read.</summary>
    public void Put(string name, string value, string? passphrase = null)
    {
        CheckName(name);
        if (passphrase is not null && passphrase.Length < MinimumPassphraseLength)
            throw new VaultException($"A passphrase needs at least {MinimumPassphraseLength} characters.");

        lock (_gate)
        {
            using var shared = CrossProcessLock();
            var document = ReadDocument();
            var kind = passphrase is null ? KindDataKey : KindPassphrase;
            var salt = passphrase is null ? null : RandomNumberGenerator.GetBytes(SaltBytes);
            var key = passphrase is null ? EnsureDataKey() : DeriveKey(passphrase, salt!);
            var plain = Encoding.UTF8.GetBytes(value);
            var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagBytes];
            try
            {
                using var aes = new AesGcm(key, TagBytes);
                aes.Encrypt(nonce, plain, cipher, tag, Aad(name, kind));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
                if (passphrase is not null)
                    CryptographicOperations.ZeroMemory(key);
            }

            document.Entries[name] = new Entry(kind, salt is null ? null : Convert.ToBase64String(salt), Convert.ToBase64String(nonce), Convert.ToBase64String(cipher), Convert.ToBase64String(tag));
            WriteDocument(document);
        }
    }

    /// <summary>Returns the secret. Throws <see cref="VaultException"/> for a missing name, a missing or wrong passphrase, or a changed entry.</summary>
    public string Get(string name, string? passphrase = null)
    {
        CheckName(name);
        lock (_gate)
        {
            if (!ReadDocument().Entries.TryGetValue(name, out var entry))
                throw new VaultException($"No secret named '{name}'.");

            byte[] key;
            if (entry.Kind == KindPassphrase)
            {
                if (passphrase is null)
                    throw new VaultException($"Secret '{name}' needs its passphrase.");

                key = DeriveKey(passphrase, Convert.FromBase64String(entry.Salt ?? string.Empty));
            }
            else
            {
                key = EnsureDataKey();
            }

            byte[]? plain = null;
            try
            {
                var cipher = Convert.FromBase64String(entry.Ct);
                plain = new byte[cipher.Length];
                using var aes = new AesGcm(key, TagBytes);
                aes.Decrypt(Convert.FromBase64String(entry.Nonce), cipher, Convert.FromBase64String(entry.Tag), plain, Aad(name, entry.Kind));
                return Encoding.UTF8.GetString(plain);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
            {
                throw new VaultException($"Secret '{name}' could not be decrypted: wrong passphrase, or the vault was changed.");
            }
            finally
            {
                if (plain is not null)
                    CryptographicOperations.ZeroMemory(plain);

                if (entry.Kind == KindPassphrase)
                    CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    public bool Remove(string name)
    {
        CheckName(name);
        lock (_gate)
        {
            using var shared = CrossProcessLock();
            var document = ReadDocument();
            if (!document.Entries.Remove(name))
                return false;

            WriteDocument(document);
            return true;
        }
    }

    private static void CheckName(string name)
    {
        if (string.IsNullOrEmpty(name) || !NameRule().IsMatch(name))
            throw new VaultException("A secret name is 1 to 64 letters, digits, '.', '_' or '-', starting with a letter or digit.");
    }

    private static byte[] Aad(string name, string kind) => Encoding.UTF8.GetBytes($"aidevhelpers-vault|{FormatVersion}|{name}|{kind}");

    private static byte[] DeriveKey(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, KeyBytes);

    private void LoadOrUpgradeDataKey(IKeyProtector old)
    {
        if (!File.Exists(_keyPath))
            return;

        var wrapped = File.ReadAllBytes(_keyPath);
        try
        {
            _dataKey = _protector.Unprotect(wrapped);
            return;
        }
        catch (CryptographicException)
        {
            // Not wrapped by the new protector yet: unwrap with the old one and rewrap below.
        }

        byte[] key;
        try
        {
            key = old.Unprotect(wrapped);
        }
        catch (CryptographicException)
        {
            throw new VaultException("The vault key could not be unwrapped by the previous protector, so it cannot be moved to the TPM.");
        }

        if (key.Length != KeyBytes)
            throw new VaultException("The vault key file is damaged.");

        WriteAtomic(_keyPath, _protector.Protect(key));
        _dataKey = key;
    }

    private void LoadDataKey()
    {
        if (!File.Exists(_keyPath))
            return;

        try
        {
            _dataKey = _protector.Unprotect(File.ReadAllBytes(_keyPath));
        }
        catch (CryptographicException)
        {
            throw new VaultException("The vault key was not protected by this machine, so the vault cannot be opened here. Restore from a recovery export or re-enter the secrets.");
        }

        if (_dataKey.Length != KeyBytes)
            throw new VaultException("The vault key file is damaged.");
    }

    private byte[] EnsureDataKey()
    {
        if (_dataKey is not null)
            return _dataKey;

        // Another process may have created the key since this vault was opened.
        LoadDataKey();
        if (_dataKey is not null)
            return _dataKey;

        var key = RandomNumberGenerator.GetBytes(KeyBytes);
        WriteAtomic(_keyPath, _protector.Protect(key));
        _dataKey = key;
        return key;
    }

    /// <summary>One writer at a time across processes, so two changes cannot overwrite each other or create two data keys.</summary>
    private HeldMutex CrossProcessLock() =>
        new("Global\\AiDevHelpers.SecretVault." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_keyPath.ToUpperInvariant())))[..32]);

    private sealed class HeldMutex : IDisposable
    {
        private readonly Mutex _mutex;

        public HeldMutex(string name)
        {
            _mutex = new Mutex(false, name);
            try
            {
                if (!_mutex.WaitOne(TimeSpan.FromSeconds(10)))
                {
                    _mutex.Dispose();
                    throw new VaultException("The vault is busy.");
                }
            }
            catch (AbandonedMutexException)
            {
                // The owner died; the files are replaced atomically, so they are whole.
            }
        }

        public void Dispose()
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }

    private Document ReadDocument()
    {
        if (!File.Exists(_dataPath))
            return new Document(FormatVersion, []);

        try
        {
            var document = JsonSerializer.Deserialize<Document>(File.ReadAllBytes(_dataPath), Json);
            if (document is null || document.Version != FormatVersion || document.Entries is null)
                throw new VaultException("The vault file has an unknown format.");

            return document;
        }
        catch (JsonException)
        {
            throw new VaultException("The vault file is damaged.");
        }
    }

    private void WriteDocument(Document document) => WriteAtomic(_dataPath, JsonSerializer.SerializeToUtf8Bytes(document, Json));

    private static void WriteAtomic(string path, byte[] content)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, content);
        AiDevHelpers.Common.HeldFile.Replace(temporary, path);
    }
}
