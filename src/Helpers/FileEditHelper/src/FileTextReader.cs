using System.Security.Cryptography;
using System.Text;
using AiDevHelpers.Common;

namespace AiDevHelpers.Helpers.FileEditHelper;

/// <summary>One numbered line of a read.</summary>
public sealed record FileLine(int N, string Text);

/// <summary>The result of reading a text file. On failure <see cref="Error"/> says why and nothing else is set.</summary>
public sealed record FileReadResult(
    bool Ok,
    string? Error,
    string? FullPath = null,
    string? Encoding = null,
    long Bytes = 0,
    string? Sha256 = null,
    string? LineEndings = null,
    int LineCount = 0,
    int? StartLine = null,
    int? EndLine = null,
    IReadOnlyList<FileLine>? Lines = null,
    bool Truncated = false,
    int? NextLine = null);

/// <summary>
/// Reads a text file inside a root: detects its encoding from the byte order mark, refuses what cannot be decoded as text, and returns
/// numbered lines for an optional range. sha256 and lineCount describe the whole file, whatever range is asked for.
/// </summary>
public static class FileTextReader
{
    /// <summary>Most lines one read returns. A longer range returns this many, with <see cref="FileReadResult.NextLine"/> set.</summary>
    public const int MaxLinesPerRead = 2000;

    /// <summary>Reads <paramref name="filePath"/> (absolute, or relative to <paramref name="root"/>) inside <paramref name="root"/>.</summary>
    public static FileReadResult Read(string? filePath, string? root, int? startLine = null, int? endLine = null)
    {
        var check = WorkspacePathGuard.Resolve(filePath, root);
        if (!check.Ok)
        {
            return new FileReadResult(false, check.Error);
        }

        if (Directory.Exists(check.FullPath))
        {
            return new FileReadResult(false, Strings.Format("ReadIsDirectory", check.FullPath));
        }

        if (!File.Exists(check.FullPath))
        {
            return new FileReadResult(false, Strings.Format("ReadNotFound", check.FullPath));
        }

        var bytes = File.ReadAllBytes(check.FullPath);
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        if (!TryDecode(bytes, out var text, out var encoding, out var error))
        {
            return new FileReadResult(false, error, check.FullPath);
        }

        if (HasLoneCarriageReturn(text))
        {
            return new FileReadResult(false, Strings.Get("ReadLoneCarriageReturn"), check.FullPath);
        }

        var all = SplitLines(text);
        var endings = LineEndingsOf(text);
        var lineCount = all.Count;

        if (startLine is { } s && s < 1)
        {
            return new FileReadResult(false, Strings.Get("ReadStartLineInvalid"), check.FullPath);
        }

        if (startLine is { } s2 && endLine is { } e2 && e2 < s2)
        {
            return new FileReadResult(false, Strings.Get("ReadEndBeforeStart"), check.FullPath);
        }

        if (startLine is { } s3 && s3 > lineCount)
        {
            return new FileReadResult(false, Strings.Format("ReadStartPastEnd", lineCount), check.FullPath);
        }

        var from = startLine ?? 1;
        var to = Math.Min(endLine ?? lineCount, lineCount);
        var capped = Math.Min(to, from + MaxLinesPerRead - 1);
        var truncated = capped < to;
        var lines = new List<FileLine>();
        for (var n = from; n <= capped && lineCount > 0; n++)
        {
            lines.Add(new FileLine(n, all[n - 1]));
        }

        return new FileReadResult(
            Ok: true,
            Error: null,
            FullPath: check.FullPath,
            Encoding: encoding,
            Bytes: bytes.Length,
            Sha256: sha,
            LineEndings: endings,
            LineCount: lineCount,
            StartLine: startLine is null && endLine is null ? null : from,
            EndLine: startLine is null && endLine is null ? null : Math.Max(from - 1, capped),
            Lines: lines,
            Truncated: truncated,
            NextLine: truncated ? capped + 1 : null);
    }

    /// <summary>Detects the encoding by byte order mark (UTF-32 before UTF-16), or decodes strict UTF-8 when there is none. NUL bytes with no mark are not text.</summary>
    private static bool TryDecode(byte[] bytes, out string text, out string encoding, out string? error)
    {
        text = string.Empty;
        error = null;
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            return Decode(new UTF32Encoding(false, false, true), bytes, 4, "utf-32le", out text, out encoding, out error);
        }

        if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
        {
            return Decode(new UTF32Encoding(true, false, true), bytes, 4, "utf-32be", out text, out encoding, out error);
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Decode(new UTF8Encoding(false, true), bytes, 3, "utf-8-bom", out text, out encoding, out error);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Decode(new UnicodeEncoding(false, false, true), bytes, 2, "utf-16le", out text, out encoding, out error);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Decode(new UnicodeEncoding(true, false, true), bytes, 2, "utf-16be", out text, out encoding, out error);
        }

        if (bytes.Contains((byte)0))
        {
            encoding = "none";
            error = Strings.Get("ReadNotText");
            return false;
        }

        return Decode(new UTF8Encoding(false, true), bytes, 0, "utf-8", out text, out encoding, out error);
    }

    private static bool Decode(Encoding enc, byte[] bytes, int skip, string name, out string text, out string encoding, out string? error)
    {
        encoding = name;
        error = null;
        try
        {
            text = enc.GetString(bytes, skip, bytes.Length - skip);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            error = Strings.Get("ReadNotText");
            return false;
        }
    }

    private static bool HasLoneCarriageReturn(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lines without their line endings. A trailing newline adds no line; an empty file has none.</summary>
    private static List<string> SplitLines(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        var parts = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        if (parts.Count > 0 && parts[^1].Length == 0)
        {
            parts.RemoveAt(parts.Count - 1);
        }

        return parts;
    }

    private static string LineEndingsOf(string text)
    {
        var crlf = 0;
        var lf = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n')
            {
                continue;
            }

            if (i > 0 && text[i - 1] == '\r')
            {
                crlf++;
            }
            else
            {
                lf++;
            }
        }

        return (crlf, lf) switch
        {
            (0, 0) => "none",
            (> 0, 0) => "CRLF",
            (0, > 0) => "LF",
            _ => "mixed",
        };
    }
}
