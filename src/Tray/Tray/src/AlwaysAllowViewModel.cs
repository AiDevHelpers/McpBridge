using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>One always-allowed tool's row on the Always allowed tab.</summary>
public sealed class AlwaysAllowRow(string name, string resetText)
{
    public string Name { get; } = name;

    public string ResetText { get; } = resetText;
}

/// <summary>
/// The Always allowed tab: the tools the person chose "Always allow" for, with a Reset approval button per tool. Reset removes that
/// tool from the store, so its next call asks again.
/// </summary>
public sealed class AlwaysAllowViewModel : ObservableObject
{
    private readonly AlwaysAllowStore _store;

    public AlwaysAllowViewModel(AlwaysAllowStore store)
    {
        _store = store;
        Refresh();
    }

    private string? _message;

    public ObservableCollection<AlwaysAllowRow> Rows { get; } = [];

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyText => Strings.Get("AllowedEmpty");

    /// <summary>The note after a Reset, or null when there is nothing to say.</summary>
    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    /// <summary>Reloads the list from the store.</summary>
    public void Refresh()
    {
        Rows.Clear();
        foreach (var name in _store.List())
        {
            Rows.Add(new AlwaysAllowRow(name, Strings.Get("AllowedReset")));
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Removes the approval for one tool, then shows the list as it now stands.</summary>
    public void Reset(string toolName)
    {
        _store.Reset(toolName);
        Refresh();
        Message = Strings.Format("AllowedResetDone", toolName);
    }
}
