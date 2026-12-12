using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiDevHelpers.MCP.Core.ProviderConfig;

/// <summary>
/// Adds or updates one server entry in a JSON client config without disturbing anything else in the file. The edit is
/// refused rather than guessed when the file cannot be rewritten faithfully (comments, trailing commas, a root that is
/// not an object). Safety steps: optimistic concurrency (the file is re-read just before the swap and the edit is
/// redone if another process changed it), a timestamped backup, an atomic replace, and a read-back that proves the rest
/// of the document is unchanged (restoring the backup if not).
/// </summary>
internal static class JsonConfigEditor
{
    private const int MaxAttempts = 5;
    private const int KeepBackups = 3;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonDocumentOptions StrictOptions = new() { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false };
    private static readonly JsonDocumentOptions LenientOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static EditOutcome Upsert(string path, string rootKey, string entryKey, JsonObject desired, bool createIfMissing)
    {
        EditOutcome last = new(false, false, false, Strings.Get("ConfigNotAttempted"), ConfigFailure.ChangedConcurrently);
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            last = UpsertOnce(path, rootKey, entryKey, desired, createIfMissing);
            if (last.FailureReason is not (ConfigFailure.ChangedConcurrently or ConfigFailure.Locked))
            {
                return last;
            }

            Thread.Sleep(50 * attempt);
        }

        return last;
    }

    private static EditOutcome UpsertOnce(string path, string rootKey, string entryKey, JsonObject desired, bool createIfMissing)
    {
        bool exists = File.Exists(path);
        if (!exists && !createIfMissing)
        {
            return Fail(ConfigFailure.NotInstalled, Strings.Format("ConfigNotCreated", path));
        }

        byte[] original;
        try
        {
            original = exists ? ReadShared(path) : [];
        }
        catch (IOException ex)
        {
            return Fail(ConfigFailure.Locked, Strings.Format("ConfigCannotRead", path, ex.Message));
        }

        bool hasBom = original.Length >= 3 && original[0] == 0xEF && original[1] == 0xBB && original[2] == 0xBF;
        string text = Encoding.UTF8.GetString(original, hasBom ? 3 : 0, original.Length - (hasBom ? 3 : 0));

        (JsonObject? root, EditOutcome? parseFailure) = ParseRoot(path, text);
        if (root is null)
        {
            return parseFailure!;
        }

        JsonObject? container;
        if (root[rootKey] is null)
        {
            container = new JsonObject();
            root[rootKey] = container;
        }
        else
        {
            container = root[rootKey] as JsonObject;
            if (container is null)
            {
                return Fail(ConfigFailure.UnexpectedStructure, Strings.Format("ConfigContainerNotObject", rootKey, path));
            }
        }

        string? existingKey = container.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k, entryKey, StringComparison.OrdinalIgnoreCase));
        if (existingKey is not null && JsonNode.DeepEquals(container[existingKey], desired))
        {
            return new EditOutcome(true, AlreadyConfigured: true, Created: false, Strings.Format("ConfigAlreadyConfigured", path));
        }

        JsonNode? before = root.DeepClone();
        container[existingKey ?? entryKey] = desired.DeepClone();

        byte[] outBytes = Serialize(root, text, hasBom, exists);

        // In-memory proof: the new document is valid, holds the entry, and differs from the old one in that entry only.
        if (!OnlyEntryDiffers(outBytes, before, rootKey, existingKey ?? entryKey, desired))
        {
            return Fail(ConfigFailure.VerifyFailed, Strings.Get("ConfigVerifyBeforeWrite"));
        }

        (string? backup, EditOutcome? commitFailure) = Commit(path, exists, original, outBytes);
        if (commitFailure is not null)
        {
            return commitFailure;
        }

        EditOutcome? readBackFailure = ReadBack(path, before, rootKey, existingKey ?? entryKey, desired, backup);
        if (readBackFailure is not null)
        {
            return readBackFailure;
        }

        return new EditOutcome(
            true,
            AlreadyConfigured: false,
            Created: !exists,
            Strings.Format(exists ? "ConfigUpdated" : "ConfigCreated", path),
            BackupPath: backup);
    }

    // Same line endings, BOM and trailing newline as the original, so the file diff is the entry (and indentation) only.
    private static byte[] Serialize(JsonObject root, string originalText, bool hasBom, bool existed)
    {
        string newline = originalText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string json = root.ToJsonString(WriteOptions).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (newline == "\r\n")
        {
            json = json.Replace("\n", "\r\n", StringComparison.Ordinal);
        }

        string output = (hasBom ? "﻿" : "") + json + (originalText.EndsWith('\n') || !existed ? newline : "");
        return new UTF8Encoding(false).GetBytes(output);
    }

    private static (JsonObject? Root, EditOutcome? Failure) ParseRoot(string path, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (new JsonObject(), null);
        }

        try
        {
            return JsonNode.Parse(text, nodeOptions: null, StrictOptions) is JsonObject parsed
                ? (parsed, null)
                : (null, Fail(ConfigFailure.UnexpectedStructure, Strings.Format("ConfigRootNotObject", path)));
        }
        catch (JsonException)
        {
            return (null, TryLenient(text)
                ? Fail(ConfigFailure.CommentsOrTrailingCommas, Strings.Format("ConfigCommentsRefused", path))
                : Fail(ConfigFailure.InvalidJson, Strings.Format("ConfigInvalidJson", path)));
        }
    }

    // Writes the new bytes beside the file, re-checks that nobody else changed the file, keeps a backup of the original,
    // then swaps atomically. Returns the backup path, or a failure.
    private static (string? Backup, EditOutcome? Failure) Commit(string path, bool exists, byte[] original, byte[] outBytes)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        string temp = path + ".aidevhelpers-tmp-" + Guid.NewGuid().ToString("N")[..8];
        string? backup = null;
        try
        {
            File.WriteAllBytes(temp, outBytes);

            // Optimistic concurrency: another writer may have changed the file since we read it. If so, start over.
            byte[] now = File.Exists(path) ? ReadShared(path) : [];
            if (!SHA256.HashData(now).AsSpan().SequenceEqual(SHA256.HashData(original)))
            {
                File.Delete(temp);
                return (null, Fail(ConfigFailure.ChangedConcurrently, Strings.Format("ConfigChangedConcurrently", path)));
            }

            if (exists)
            {
                backup = path + ".bak-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
                File.WriteAllBytes(backup, original);
                File.Replace(temp, path, null);
                PruneBackups(path);
            }
            else
            {
                File.Move(temp, path);
            }

            return (backup, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            return (null, Fail(ConfigFailure.Locked, Strings.Format("ConfigReplaceFailed", path, ex.Message)));
        }
    }

    // Reads the file back and proves the rest of the document is unchanged; restores the backup if not.
    private static EditOutcome? ReadBack(string path, JsonNode? before, string rootKey, string entryKey, JsonObject desired, string? backup)
    {
        try
        {
            if (OnlyEntryDiffers(ReadShared(path), before, rootKey, entryKey, desired))
            {
                return null;
            }

            if (backup is not null)
            {
                File.Copy(backup, path, overwrite: true);
            }

            return Fail(ConfigFailure.VerifyFailed, Strings.Format("ConfigRestored", path), backup);
        }
        catch (IOException ex)
        {
            return Fail(ConfigFailure.Locked, Strings.Format("ConfigReadBackFailed", path, ex.Message), backup);
        }
    }

    private static bool OnlyEntryDiffers(byte[] bytes, JsonNode? before, string rootKey, string entryKey, JsonObject desired)
    {
        try
        {
            string t = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
            if (JsonNode.Parse(t, nodeOptions: null, StrictOptions) is not JsonObject after)
            {
                return false;
            }

            JsonObject? afterContainer = after[rootKey] as JsonObject;
            if (afterContainer is null || !JsonNode.DeepEquals(afterContainer[entryKey], desired))
            {
                return false;
            }

            // Compare everything except the entry itself.
            JsonObject expected = (JsonObject)before!.DeepClone();
            if (expected[rootKey] is JsonObject expectedContainer)
            {
                _ = expectedContainer.Remove(entryKey);
            }

            _ = afterContainer.Remove(entryKey);
            return JsonNode.DeepEquals(expected, after);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryLenient(string text)
    {
        try
        {
            _ = JsonNode.Parse(text, nodeOptions: null, LenientOptions);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static byte[] ReadShared(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static void PruneBackups(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (dir is null)
            {
                return;
            }

            foreach (string old in Directory.EnumerateFiles(dir, Path.GetFileName(path) + ".bak-*").OrderDescending().Skip(KeepBackups))
            {
                File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pruning is housekeeping; a leftover backup is harmless.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    private static EditOutcome Fail(string reason, string message, string? backup = null) => new(false, false, false, message, reason, backup);
}
