using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>
/// The Logs page's state: the channels found in the log folder, the last lines of the selected one, and a text filter over them.
/// Read-only; it reads the files with shared access so a running sink can keep writing.
/// </summary>
public sealed class LogsViewModel : ObservableObject
{
    private readonly string _directory;
    private List<string> _all = [];
    private string? _selectedChannel;
    private string _searchText = string.Empty;

    public LogsViewModel(string directory)
    {
        _directory = directory;
        Channels = new ObservableCollection<string>(LogFiles.Channels(directory));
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

    /// <summary>Case-insensitive text; empty shows every line.</summary>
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

    /// <summary>Reads the newest <paramref name="maxLines"/> lines of the selected channel, across its files in time order.</summary>
    public void Load(int maxLines = 2000)
    {
        if (string.IsNullOrEmpty(SelectedChannel))
        {
            _all = [];
            ApplyFilter();
            return;
        }

        var lines = new List<string>();
        foreach (var file in LogFiles.Find(_directory, SelectedChannel).Reverse())
        {
            lines.InsertRange(0, ReadLines(file));
            if (lines.Count >= maxLines)
            {
                break;
            }
        }

        _all = lines.Count > maxLines ? lines.GetRange(lines.Count - maxLines, maxLines) : lines;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Lines.Clear();
        foreach (var line in _all.Where(line => SearchText.Length == 0 || line.Contains(SearchText, StringComparison.OrdinalIgnoreCase)))
        {
            Lines.Add(line);
        }
    }

    private static IEnumerable<string> ReadLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }
}
