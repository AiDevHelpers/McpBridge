using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AiDevHelpers.Helpers.ConfigHelper;
using AiDevHelpers.Helpers.LogSink;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>
/// The Logs page's state: the channels found in the log folder, the last lines of the selected one, a live tail, and filters over them.
/// It reads the files with shared access so a running sink can keep writing. Export writes a redacted copy into the log folder.
/// </summary>
public sealed class LogsViewModel : ObservableObject
{
    private static readonly TimeSpan FilterTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly string[] StampFormats = ["yyyy-MM-ddTHH:mm:ss.fff"];

    private readonly string _directory;
    private List<string> _all = [];
    private string? _selectedChannel;
    private string _searchText = string.Empty;
    private bool _useRegex;
    private DateTime? _from;
    private DateTime? _to;
    private bool _paused;
    private string? _filterError;
    private int _maxLines = 2000;
    private string? _minLevel;

    // The level codes the sink writes, lowest first. A line's code sits at a fixed place after its 23-character timestamp.
    private static readonly string[] LevelCodes = ["TRC", "DBG", "INF", "WRN", "ERR", "CRT"];

    // The tail position: the file being followed and the byte offset just past its last complete line.
    private string? _tailFile;
    private long _tailOffset;

    private readonly record struct Chunk(List<string> Lines, long Offset);

    /// <summary>The channel that reads the Windows Event Log instead of a file. It is listed only when an event source is given.</summary>
    public const string EventLogChannel = "eventlog";

    private readonly IEventLogSource? _eventLog;

    private readonly Func<IReadOnlyList<string>>? _ideLogRoots;

    /// <param name="directory">The folder the sinks write to.</param>
    /// <param name="eventLog">The Event Log reader; null hides that channel.</param>
    /// <param name="ideLogRoots">The exthost folders the running IDE windows report; null hides the IDE channels.</param>
    public LogsViewModel(string directory, IEventLogSource? eventLog = null, Func<IReadOnlyList<string>>? ideLogRoots = null)
    {
        _directory = directory;
        _eventLog = eventLog;
        _ideLogRoots = ideLogRoots;
        Channels = new ObservableCollection<string>(LogFiles.Channels(directory));
        if (eventLog is not null)
        {
            Channels.Add(EventLogChannel);
        }

        RefreshIdeChannels();
        RefreshPluginChannels();
    }

    private const string PluginPrefix = "plugin:";

    private string PluginFolder(string id) => Path.Combine(_directory, "plugins", id);

    private void RefreshPluginChannels()
    {
        var root = Path.Combine(_directory, "plugins");
        if (!System.IO.Directory.Exists(root))
        {
            return;
        }

        foreach (var channel in System.IO.Directory.GetDirectories(root).Select(Path.GetFileName)
            .Where(id => PluginLogFactory.IsPluginId(id!)).Order(StringComparer.Ordinal).Select(id => PluginPrefix + id))
        {
            if (!Channels.Contains(channel))
            {
                Channels.Add(channel);
            }
        }
    }

    /// <summary>Adds the IDE channels that appeared and drops the ones that went, keeping the selected one.</summary>
    private void RefreshIdeChannels()
    {
        if (_ideLogRoots is null)
        {
            return;
        }

        var wanted = IdeLogChannels.Files(_ideLogRoots()).Select(file => IdeLogChannels.Prefix + file).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var stale in Channels.Where(c => c.StartsWith(IdeLogChannels.Prefix, StringComparison.Ordinal) && !wanted.Contains(c) && c != SelectedChannel).ToList())
        {
            Channels.Remove(stale);
        }

        foreach (var channel in wanted.OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
        {
            if (!Channels.Contains(channel))
            {
                Channels.Add(channel);
            }
        }
    }

    /// <summary>The files a channel reads, oldest first. An IDE channel is one file, and only while the guard accepts it.</summary>
    private IReadOnlyList<string> FilesOf(string channel)
    {
        if (channel.StartsWith(PluginPrefix, StringComparison.Ordinal))
        {
            var id = channel[PluginPrefix.Length..];
            return PluginLogFactory.IsPluginId(id) ? LogFiles.Find(PluginFolder(id), PluginLogFactory.Channel) : [];
        }

        if (!channel.StartsWith(IdeLogChannels.Prefix, StringComparison.Ordinal))
        {
            return LogFiles.Find(_directory, channel);
        }

        var file = _ideLogRoots is null ? null : IdeLogChannels.Resolve(channel, _ideLogRoots());
        return file is null || !File.Exists(file) ? [] : [file];
    }

    /// <summary>The folder the channels were read from.</summary>
    public string Directory => _directory;

    public ObservableCollection<string> Channels { get; }

    public ObservableCollection<string> Lines { get; } = [];

    public string? SelectedChannel
    {
        get => _selectedChannel;
        set => SetProperty(ref _selectedChannel, value);
    }

    /// <summary>Case-insensitive text (or a regex when <see cref="UseRegex"/> is set); empty shows every line.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>When true, <see cref="SearchText"/> is a regular expression. A bad or slow pattern shows no lines and sets <see cref="FilterError"/>.</summary>
    public bool UseRegex
    {
        get => _useRegex;
        set
        {
            if (SetProperty(ref _useRegex, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>Lines stamped before this time are hidden. Null means no lower bound. Lines without a timestamp are hidden while a bound is set.</summary>
    public DateTime? From
    {
        get => _from;
        set
        {
            if (SetProperty(ref _from, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>Lines stamped after this time are hidden. Null means no upper bound.</summary>
    public DateTime? To
    {
        get => _to;
        set
        {
            if (SetProperty(ref _to, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>The lowest level shown, as its three-letter code (for example WRN). Null shows every line. Lines with no level code are hidden while a level is set.</summary>
    public string? MinLevel
    {
        get => _minLevel;
        set
        {
            if (SetProperty(ref _minLevel, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>The level code a sink line carries (TRC to CRT), or null when the line has none.</summary>
    public static string? LevelOf(string line)
    {
        if (line.Length < 28 || line[23] != ' ' || line[27] != ' ')
        {
            return null;
        }

        var code = line.Substring(24, 3);
        return Array.IndexOf(LevelCodes, code) >= 0 ? code : null;
    }

    /// <summary>When true, <see cref="Tick"/> reads nothing new; the view holds still.</summary>
    public bool Paused
    {
        get => _paused;
        set => SetProperty(ref _paused, value);
    }

    /// <summary>Set when the filter cannot run (an invalid or too slow regex); null otherwise.</summary>
    public string? FilterError
    {
        get => _filterError;
        private set => SetProperty(ref _filterError, value);
    }

    /// <summary>
    /// Reads the newest <paramref name="maxLines"/> lines of the selected channel, across its files in time order, and sets the tail
    /// position at the end of the newest file's last complete line.
    /// </summary>
    public void Load(int maxLines = 2000)
    {
        _maxLines = maxLines;
        _tailFile = null;
        _tailOffset = 0;
        RefreshIdeChannels();
        RefreshPluginChannels();
        if (_eventLog is not null && SelectedChannel == EventLogChannel)
        {
            _all = _eventLog.ReadRecent(maxLines).ToList();
            ApplyFilter();
            return;
        }

        var lines = new List<string>();
        if (string.IsNullOrEmpty(SelectedChannel))
        {
            _all = [];
            ApplyFilter();
            return;
        }

        var files = FilesOf(SelectedChannel);
        for (var i = files.Count - 1; i >= 0 && lines.Count < maxLines; i--)
        {
            var newest = i == files.Count - 1;
            var chunk = ReadChunk(files[i], 0, consumeAll: !newest);
            if (chunk is null)
            {
                continue;
            }

            if (newest)
            {
                _tailFile = files[i];
                _tailOffset = chunk.Value.Offset;
            }

            lines.InsertRange(0, chunk.Value.Lines);
        }

        _all = lines.Count > maxLines ? lines.GetRange(lines.Count - maxLines, maxLines) : lines;
        ApplyFilter();
    }

    /// <summary>
    /// Reads lines written since the last call and appends them to the view. Follows rollover to a newer file, restarts a file that was
    /// truncated, and moves on when the followed file has been deleted. Does nothing while paused or with no channel.
    /// </summary>
    public void Tick()
    {
        if (Paused || string.IsNullOrEmpty(SelectedChannel) || SelectedChannel == EventLogChannel)
        {
            return;
        }

        var files = FilesOf(SelectedChannel).ToList();
        if (files.Count == 0)
        {
            return;
        }

        if (_tailFile is null)
        {
            // Nothing was loaded (no readable file at Load): start following the newest file from its end.
            _tailFile = files[^1];
            _tailOffset = FileLength(_tailFile);
            return;
        }

        var tailName = Path.GetFileName(_tailFile);
        var start = files.FindIndex(file => string.CompareOrdinal(Path.GetFileName(file), tailName) >= 0);
        if (start < 0)
        {
            return;
        }

        var added = new List<string>();
        for (var i = start; i < files.Count; i++)
        {
            var file = files[i];
            var from = string.Equals(Path.GetFileName(file), tailName, StringComparison.Ordinal) ? _tailOffset : 0;
            var chunk = ReadChunk(file, from, consumeAll: i < files.Count - 1);
            if (chunk is null)
            {
                continue;
            }

            added.AddRange(chunk.Value.Lines);
            _tailFile = file;
            _tailOffset = chunk.Value.Offset;
            tailName = Path.GetFileName(file);
        }

        if (added.Count > 0)
        {
            _all.AddRange(added);
            if (_all.Count > _maxLines)
            {
                _all.RemoveRange(0, _all.Count - _maxLines);
            }

            ApplyFilter();
        }
    }

    /// <summary>Empties the view without touching the files. Later ticks add only new lines.</summary>
    public void ClearView()
    {
        _all.Clear();
        Lines.Clear();
        FilterError = null;
    }

    /// <summary>Writes the lines the filters show to a new file in the log folder, redacted. Returns its path.</summary>
    public string Export()
    {
        // A colon in a file name would write an alternate data stream.
        var channel = (SelectedChannel ?? "all").Replace(':', '-');
        var path = Path.Combine(_directory, $"export-{channel}-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllLines(path, Lines.Select(line => ConfigRedactor.Redact(line)));
        return path;
    }

    private void ApplyFilter()
    {
        Lines.Clear();
        FilterError = null;
        Regex? regex = null;
        if (UseRegex && SearchText.Length > 0)
        {
            try
            {
                regex = new Regex(SearchText, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, FilterTimeout);
            }
            catch (ArgumentException)
            {
                FilterError = Strings.Get("LogsFilterInvalid");
                return;
            }
        }

        try
        {
            foreach (var line in _all)
            {
                if (Matches(line, regex))
                {
                    Lines.Add(line);
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            Lines.Clear();
            FilterError = Strings.Get("LogsFilterTimeout");
        }
    }

    private bool Matches(string line, Regex? regex)
    {
        if (MinLevel is { } min)
        {
            var level = LevelOf(line);
            if (level is null || Array.IndexOf(LevelCodes, level) < Array.IndexOf(LevelCodes, min))
            {
                return false;
            }
        }

        if (From is not null || To is not null)
        {
            if (!TryStamp(line, out var stamp))
            {
                return false;
            }

            if (From is { } from && stamp < from)
            {
                return false;
            }

            if (To is { } to && stamp > to)
            {
                return false;
            }
        }

        if (SearchText.Length == 0)
        {
            return true;
        }

        return regex is not null ? regex.IsMatch(line) : line.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads the timestamp the sink writes at the start of a line. Malformed lines return false.</summary>
    public static bool TryStamp(string line, out DateTime stamp)
    {
        var head = line.AsSpan(0, Math.Min(23, line.Length));
        return DateTime.TryParseExact(head, StampFormats[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp);
    }

    /// <summary>
    /// Reads a file from <paramref name="fromOffset"/>. Returns the complete lines and the offset just past them. A partial last line is left
    /// for the next read unless <paramref name="consumeAll"/> (the file has been rolled past), in which case it is returned as a line.
    /// If the file is now shorter than the offset it was truncated, so the read starts at 0.
    /// </summary>
    private static Chunk? ReadChunk(string path, long fromOffset, bool consumeAll)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fromOffset > stream.Length)
            {
                fromOffset = 0;
            }

            stream.Seek(fromOffset, SeekOrigin.Begin);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var data = buffer.ToArray();

            var consumed = consumeAll ? data.Length : Array.LastIndexOf(data, (byte)'\n') + 1;
            var lines = new List<string>();
            if (consumed > 0)
            {
                var parts = Encoding.UTF8.GetString(data, 0, consumed).Split('\n');
                // The last element is what follows the final newline: empty when the read ends on a line break.
                for (var i = 0; i < parts.Length - 1; i++)
                {
                    lines.Add(parts[i].TrimEnd('\r'));
                }

                if (consumeAll && parts[^1].Length > 0)
                {
                    lines.Add(parts[^1].TrimEnd('\r'));
                }
            }

            return new Chunk(lines, fromOffset + consumed);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long FileLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (IOException)
        {
            return 0;
        }
    }
}
