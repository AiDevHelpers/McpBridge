using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// The recovery export: every secret in one file sealed under a passphrase the person keeps, restorable on any machine. A secret that
/// has its own passphrase is copied as it is stored, so it stays sealed under that passphrase too.
/// </summary>
public sealed partial class SecretVault
{
    private const int MinimumExportPassphraseLength = 12;
    private const int MaximumIterations = 2_000_000;
    private const int MaximumExportBytes = 4 * 1024 * 1024;

    private sealed record ExportFile(int Version, int Iterations, string Salt, string Nonce, string Ct, string Tag);

    public byte[] Export(string passphrase)
    {
        if (passphrase.Length < MinimumExportPassphraseLength)
            throw new VaultException($"An export passphrase needs at least {MinimumExportPassphraseLength} characters.");

        lock (_gate)
        {
            // Value holds the secret itself for a data-key entry, and Stored the sealed entry for a passphrase one.
            var entries = new Dictionary<string, ExportEntry>();
            foreach (var (name, entry) in ReadDocument().Entries)
                entries[name] = entry.Kind == KindPassphrase ? new ExportEntry(null, entry) : new ExportEntry(Get(name), null);

            var plain = JsonSerializer.SerializeToUtf8Bytes(entries, Json);
            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            var key = DeriveKey(passphrase, salt);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagBytes];
            try
            {
                using var aes = new AesGcm(key, TagBytes);
                aes.Encrypt(nonce, plain, cipher, tag, ExportHeader(Pbkdf2Iterations));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
                CryptographicOperations.ZeroMemory(key);
            }

            var file = new ExportFile(FormatVersion, Pbkdf2Iterations, Convert.ToBase64String(salt), Convert.ToBase64String(nonce), Convert.ToBase64String(cipher), Convert.ToBase64String(tag));
            return JsonSerializer.SerializeToUtf8Bytes(file, Json);
        }
    }

    /// <summary>Restores an export, replacing secrets of the same name. Nothing is written unless the whole file opens and is valid.</summary>
    public int Import(byte[] blob, string passphrase)
    {
        var entries = OpenExport(blob, passphrase);
        if (entries.Any(e => !IsValidName(e.Key) || (e.Value.Value is null && e.Value.Stored is not { Kind: KindPassphrase })))
            throw new VaultException("The export holds an entry this vault cannot take.");

        foreach (var (name, entry) in entries)
        {
            if (entry.Value is not null)
                Put(name, entry.Value);
            else
                Store(name, entry.Stored!);
        }

        return entries.Count;
    }

    private sealed record ExportEntry(string? Value, Entry? Stored);

    private void Store(string name, Entry entry)
    {
        lock (_gate)
        {
            using var shared = CrossProcessLock();
            var document = ReadDocument();
            document.Entries[name] = entry;
            WriteDocument(document);
        }
    }

    private static byte[] ExportHeader(int iterations) => Encoding.UTF8.GetBytes($"aidevhelpers-export|{FormatVersion}|{iterations}");

    private static Dictionary<string, ExportEntry> OpenExport(byte[] blob, string passphrase)
    {
        const string Refusal = "The export could not be opened: wrong passphrase, or the file was changed.";
        if (blob.Length > MaximumExportBytes)
            throw new VaultException(Refusal);

        byte[]? plain = null;
        byte[]? key = null;
        try
        {
            var file = JsonSerializer.Deserialize<ExportFile>(blob, Json);
            if (file is null || file.Version != FormatVersion || file.Iterations < Pbkdf2Iterations || file.Iterations > MaximumIterations)
                throw new VaultException(Refusal);

            key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), Convert.FromBase64String(file.Salt), file.Iterations, HashAlgorithmName.SHA256, KeyBytes);
            var cipher = Convert.FromBase64String(file.Ct);
            plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(Convert.FromBase64String(file.Nonce), cipher, Convert.FromBase64String(file.Tag), plain, ExportHeader(file.Iterations));
            return JsonSerializer.Deserialize<Dictionary<string, ExportEntry>>(plain, Json) ?? throw new VaultException(Refusal);
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException or FormatException or ArgumentException)
        {
            throw new VaultException(Refusal);
        }
        finally
        {
            if (plain is not null)
                CryptographicOperations.ZeroMemory(plain);

            if (key is not null)
                CryptographicOperations.ZeroMemory(key);
        }
    }
}
