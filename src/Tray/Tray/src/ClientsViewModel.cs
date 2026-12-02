using System.Collections.ObjectModel;
using System.Globalization;
using AiDevHelpers.MCP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>One row of the Clients list, already formatted for display.</summary>
public sealed record ClientRow(string ClientId, string Name, string RegisteredText, string LastUsedText, string RevokeText);

/// <summary>Turns the server's client list into rows. Pure, so the tests check the text without a window.</summary>
public static class ClientRows
{
    public static IReadOnlyList<ClientRow> From(IEnumerable<ClientSummary> clients, string neverText, string revokeText) =>
        clients.Select(c => new ClientRow(
            c.ClientId,
            c.ClientName,
            Local(c.RegisteredUtc),
            c.LastUsedUtc is { } used ? Local(used) : neverText,
            revokeText)).ToList();

    private static string Local(DateTime utc) => utc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}

/// <summary>
/// The Clients tab's data. The window binds to it; the tray updates it through <see cref="Update"/>, and the window redraws from the
/// changes. Rows are changed in place, so the grid keeps the same collection.
/// </summary>
public sealed class ClientsViewModel : ObservableObject
{
    private string? _message;

    public ObservableCollection<ClientRow> Rows { get; } = [];

    /// <summary>Shown under the list: why it is empty, or that the server cannot be reached. Null when there is nothing to say.</summary>
    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public void Update(IReadOnlyList<ClientRow> rows, string? message)
    {
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        Message = message;
    }
}
