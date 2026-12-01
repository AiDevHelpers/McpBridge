using System.Globalization;
using AiDevHelpers.MCP.Core.Services;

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
