using System.Collections.ObjectModel;
using System.IO;
using AiDevHelpers.MCP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>How the background indexer is doing, across every MCP server process that runs one.</summary>
public enum IndexerState
{
    /// <summary>No MCP server with an indexer answers.</summary>
    NotRunning,
    Running,
    Paused,
    Indexing,
}

/// <summary>One solution row, already formatted for display.</summary>
public sealed record IndexerSolutionRow(string Solution, string Layer, string FilesText, string ReindexText, string StateText = "");

/// <summary>The tray's way to the indexers: reads each server's status and sends a command to all of them.</summary>
public interface IIndexerClient
{
    Task<IReadOnlyList<IndexerStatus>> StatusAsync(CancellationToken ct);

    /// <summary>Sends pause, resume or re-index to every indexer; returns how many acknowledged it.</summary>
    Task<int> CommandAsync(string kind, string? solution, CancellationToken ct);
}

/// <summary>
/// The Indexer page's state. Several MCP server processes may each run an indexer; the page shows them as one: running when any is,
/// paused when every running one is, the most complete row per solution. Roots, index folder and base ref are edited in the tray's
/// indexer settings file and apply when a server starts.
/// </summary>
public sealed class IndexerViewModel : ObservableObject
{
    private readonly IIndexerClient _client;
    private readonly string _settingsPath;
    private readonly Action<string> _openFolder;
    private IndexerState _state = IndexerState.NotRunning;
    private string _queueText = string.Empty;
    private string? _errorText;
    private string? _message;
    private string? _indexDirectory;
    private string? _baseRef;

    public IndexerViewModel(IIndexerClient client, string settingsPath, Action<string> openFolder)
    {
        _client = client;
        _settingsPath = settingsPath;
        _openFolder = openFolder;
        LoadSettings();
    }

    public ObservableCollection<IndexerSolutionRow> Solutions { get; } = [];

    public ObservableCollection<string> Roots { get; } = [];

    public IndexerState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(CanPause));
                OnPropertyChanged(nameof(CanResume));
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public string StateText => Strings.Get(_state switch
    {
        IndexerState.Running => "IndexerStateRunning",
        IndexerState.Paused => "IndexerStatePaused",
        IndexerState.Indexing => "IndexerStateIndexing",
        _ => "IndexerStateNone",
    });

    public bool CanPause => State is IndexerState.Running or IndexerState.Indexing;

    public bool CanResume => State == IndexerState.Paused;

    public string QueueText
    {
        get => _queueText;
        private set => SetProperty(ref _queueText, value);
    }

    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    /// <summary>The result of the last command when it failed, or after a settings change; null when there is nothing to say.</summary>
    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public string? IndexDirectory
    {
        get => _indexDirectory;
        private set => SetProperty(ref _indexDirectory, value);
    }

    public string? BaseRef
    {
        get => _baseRef;
        private set => SetProperty(ref _baseRef, value);
    }

    public async Task RefreshAsync()
    {
        var all = await _client.StatusAsync(CancellationToken.None).ConfigureAwait(true);
        var running = all.Where(s => s.Running).ToList();
        if (running.Count == 0)
        {
            State = IndexerState.NotRunning;
            QueueText = string.Empty;
            ErrorText = null;
            Replace(Solutions, []);
            LoadSettings();
            return;
        }

        State = running.All(s => s.Paused) ? IndexerState.Paused : running.Any(s => s.Current is not null) ? IndexerState.Indexing : IndexerState.Running;
        var pending = running.Sum(s => s.Pending);
        QueueText = pending == 0 ? string.Empty : Strings.Format("IndexerQueue", pending);
        var error = running.Select(s => s.LastError).FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));
        ErrorText = error is null ? null : Strings.Format("IndexerLastError", error);

        var best = new Dictionary<string, IndexerSolutionStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var solution in running.SelectMany(s => s.Solutions))
        {
            if (!best.TryGetValue(solution.Solution, out var known) || Rank(solution) > Rank(known))
            {
                best[solution.Solution] = solution;
            }
        }

        Replace(
            Solutions,
            best.Values.OrderBy(s => s.Solution, StringComparer.OrdinalIgnoreCase)
                .Select(s => new IndexerSolutionRow(
                    s.Solution,
                    s.Layer,
                    Strings.Format("IndexerFiles", s.FilesIndexed, s.FilesTotal < 0 ? "?" : s.FilesTotal),
                    Strings.Get("IndexerReindex"),
                    s.State.Length == 0 ? string.Empty : Strings.Get("IndexerState" + s.State + "Row")))
                .ToList());
        Replace(Roots, running.SelectMany(s => s.Roots).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    public Task PauseAsync() => CommandAsync(IndexerAdminWire.PauseKind, null);

    public Task ResumeAsync() => CommandAsync(IndexerAdminWire.ResumeKind, null);

    public Task ReindexAsync(string solution) => CommandAsync(IndexerAdminWire.ReindexKind, solution);

    /// <summary>Adds a root folder to the tray's indexer settings. False when it is listed already or is not a full path.</summary>
    public bool AddRoot(string folder)
    {
        var added = IndexerSettingsFile.AddRoot(_settingsPath, folder);
        LoadSettings();
        Message = added ? Strings.Get("IndexerRestartNote") : null;
        return added;
    }

    public bool RemoveRoot(string folder)
    {
        var removed = IndexerSettingsFile.RemoveRoot(_settingsPath, folder);
        LoadSettings();
        Message = removed ? Strings.Get("IndexerRestartNote") : null;
        return removed;
    }

    /// <summary>Saves the index folder and the base ref (empty means use the default).</summary>
    public void SaveSettings(string? indexDirectory, string? baseRef)
    {
        IndexerSettingsFile.Save(_settingsPath, IndexerSettingsFile.Load(_settingsPath) with { IndexDirectory = Clean(indexDirectory), BaseRef = Clean(baseRef) });
        LoadSettings();
        Message = Strings.Get("IndexerRestartNote");
    }

    /// <summary>Opens the folder that holds the index databases: the saved one, else %ProgramData%\AiDevHelpers\index.</summary>
    public void OpenIndexFolder() => _openFolder(DefaultFolder(IndexDirectory));

    internal static string DefaultFolder(string? indexDirectory) =>
        string.IsNullOrWhiteSpace(indexDirectory)
            ? Path.Combine(Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", "AiDevHelpers", "index")
            : indexDirectory;

    private async Task CommandAsync(string kind, string? solution)
    {
        var acknowledged = await _client.CommandAsync(kind, solution, CancellationToken.None).ConfigureAwait(true);
        Message = acknowledged > 0 ? null : Strings.Get("IndexerCommandFailed");
        await RefreshAsync().ConfigureAwait(true);
    }

    private void LoadSettings()
    {
        var saved = IndexerSettingsFile.Load(_settingsPath);
        IndexDirectory = saved.IndexDirectory;
        BaseRef = saved.BaseRef;
        if (State == IndexerState.NotRunning)
        {
            Replace(Roots, saved.Roots.ToList());
        }
    }

    // What needs attention wins over what is finished; then the most complete.
    private static long Rank(IndexerSolutionStatus s) =>
        (s.State switch { "Indexing" => 4, "Failed" => 3, "Done" => 2, "Queued" => 1, _ => 0 } * 10_000_000L)
        + (s.Layer switch { "L0" => 1, "L1" => 2, "L2" => 3, _ => 0 } * 1_000_000) + s.FilesIndexed;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        // Refilling an unchanged grid every few seconds would lose the person's scroll and selection.
        if (target.SequenceEqual(items))
        {
            return;
        }

        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
