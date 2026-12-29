using System.IO;
using System.Text.RegularExpressions;
using AiDevHelpers.Helpers.ConfigHelper;

namespace AiDevHelpers.Helpers.LogSink;

/// <summary>
/// Writes one channel's log to <c>{channel}-{yyyyMMdd}-{seq}.log</c> under a folder. Each message is one line: CR and LF are written as
/// escapes, long lines are cut, and secret-looking JSON values are masked. A file is rolled when it reaches <c>maxBytes</c>, and the
/// oldest files of the channel are deleted beyond <c>retainFiles</c>.
/// </summary>
public sealed class LogFileSink : IDisposable
{
    private const string Truncated = "[truncated]";

    private readonly string _directory;
    private readonly string _channel;
    private readonly long _maxBytes;
    private readonly int _retainFiles;
    private readonly int _maxLineLength;
    private readonly object _gate = new();
    private readonly TimeProvider _clock;
    private string _path;

    public LogFileSink(string directory, string channel, long maxBytes, int retainFiles, int maxLineLength = 4096, TimeProvider? clock = null)
    {
        if (!Regex.IsMatch(channel, "^[a-z]+$"))
        {
            throw new ArgumentException(Strings.Get("LogChannelInvalid"), nameof(channel));
        }

        _directory = directory;
        _channel = channel;
        _maxBytes = maxBytes;
        _retainFiles = Math.Max(1, retainFiles);
        _maxLineLength = maxLineLength;
        _clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(_directory);
        _path = OpenPath();
        Prune();
    }

    /// <summary>Appends one message as a line. Never throws for a write failure: logging must not break the process.</summary>
    public void Write(string message)
    {
        lock (_gate)
        {
            try
            {
                var now = _clock.GetLocalNow().DateTime;
                var today = now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
                var rolled = false;
                if (!Path.GetFileName(_path).StartsWith($"{_channel}-{today}-", StringComparison.Ordinal))
                {
                    _path = Path.Combine(_directory, $"{_channel}-{today}-000001.log");
                    rolled = true;
                }

                var line = $"{now:yyyy-MM-ddTHH:mm:ss.fff} {Clean(message)}";
                File.AppendAllText(_path, line + Environment.NewLine);
                if (new FileInfo(_path).Length >= _maxBytes)
                {
                    _path = NextPath(_path);
                    rolled = true;
                }

                if (rolled)
                {
                    Prune();
                }
            }
            catch (IOException)
            {
                // A locked or full disk drops the line; the process keeps running.
            }
            catch (UnauthorizedAccessException)
            {
                // The folder is not writable for this user; the line is dropped.
            }
        }
    }

    public void Dispose()
    {
    }

    private string Clean(string message)
    {
        var escaped = message.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        if (escaped.Length > _maxLineLength)
        {
            escaped = escaped[.._maxLineLength] + Truncated;
        }

        return ConfigRedactor.Redact(escaped);
    }

    private string OpenPath()
    {
        var today = _clock.GetLocalNow().ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var existing = LogFiles.Find(_directory, _channel).LastOrDefault();
        if (existing is null || !Path.GetFileName(existing).StartsWith($"{_channel}-{today}-", StringComparison.Ordinal))
        {
            return Path.Combine(_directory, $"{_channel}-{today}-000001.log");
        }

        return new FileInfo(existing).Length >= _maxBytes ? NextPath(existing) : existing;
    }

    /// <summary>The next file of the same day: the name is channel-date-seq, so only seq goes up.</summary>
    private string NextPath(string current)
    {
        var parts = Path.GetFileNameWithoutExtension(current).Split('-');
        var seq = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) + 1;
        return Path.Combine(_directory, $"{_channel}-{parts[1]}-{seq:D6}.log");
    }

    private void Prune()
    {
        var files = LogFiles.Find(_directory, _channel);
        foreach (var old in files.Take(Math.Max(0, files.Count - _retainFiles)))
        {
            try
            {
                File.Delete(old);
            }
            catch (IOException)
            {
                // Still open by a reader; it is removed on a later roll.
            }
        }
    }
}

/// <summary>Sends a process's System.Diagnostics.Trace output to a sink, so Trace.TraceWarning and similar calls reach the log.</summary>
public sealed class LogSinkTraceListener : System.Diagnostics.TraceListener
{
    private readonly LogFileSink _sink;

    public LogSinkTraceListener(LogFileSink sink) => _sink = sink;

    public override void Write(string? message)
    {
        if (!string.IsNullOrEmpty(message))
        {
            _sink.Write(message);
        }
    }

    public override void WriteLine(string? message) => Write(message);
}

/// <summary>Finds the log files the sink wrote. Names are <c>{channel}-{yyyyMMdd}-{seq}.log</c>, so ordinal name order is time order.</summary>
public static class LogFiles
{
    private static readonly Regex NamePattern = new(@"^(?<channel>[a-z]+)-\d{8}-\d{6}\.log$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> Find(string directory, string channel)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.GetFiles(directory)
            .Where(file => NamePattern.Match(Path.GetFileName(file)) is { Success: true } match && match.Groups["channel"].Value == channel)
            .OrderBy(file => Path.GetFileName(file), StringComparer.Ordinal)
            .ToList();
    }

    public static IReadOnlyList<string> Channels(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.GetFiles(directory)
            .Select(file => NamePattern.Match(Path.GetFileName(file)))
            .Where(match => match.Success)
            .Select(match => match.Groups["channel"].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }
}
