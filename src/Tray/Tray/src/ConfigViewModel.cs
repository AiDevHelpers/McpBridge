using System.Collections.ObjectModel;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>One file row on the Config page, already formatted for display. Content is redacted.</summary>
public sealed record ConfigFileRow(string Label, string Path, bool Readable, string? Content, string StatusText);

/// <summary>
/// The Config page's state: the files from the latest snapshot, and the redacted content of the selected one. Read-only; the page
/// never writes these files (the Settings tab does that for the toggles).
/// </summary>
public sealed class ConfigViewModel : ObservableObject, IDisposable
{
    private readonly IDisposable _subscription;
    private ConfigFileRow? _selected;

    public ConfigViewModel(IObservable<ConfigSnapshot> snapshots, IScheduler scheduler)
    {
        _subscription = snapshots.ObserveOn(scheduler).Subscribe(snapshot =>
        {
            Rows.Clear();
            foreach (var file in snapshot.Files)
            {
                Rows.Add(new ConfigFileRow(file.Label, file.Path, file.Readable, file.Content, StatusFor(file)));
            }

            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(SelectedContent));
        });
    }

    public ObservableCollection<ConfigFileRow> Rows { get; } = [];

    public bool IsEmpty => Rows.Count == 0;

    public ConfigFileRow? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(SelectedContent));
            }
        }
    }

    /// <summary>The redacted content of the selected file, or empty when nothing is selected or it was not read.</summary>
    public string SelectedContent => Selected?.Content ?? string.Empty;

    public void Dispose() => _subscription.Dispose();

    private static string StatusFor(ConfigFileEntry file) =>
        file.Readable ? Strings.Get("ConfigStatusReadable") : Strings.Get(file.Error is null ? "ConfigStatusMissing" : "ConfigStatusRefused");
}
