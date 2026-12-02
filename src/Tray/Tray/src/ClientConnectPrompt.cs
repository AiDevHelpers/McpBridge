using System.Globalization;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.Tray;

/// <summary>What the connection prompt shows. Pure, so the tests check it without a window.</summary>
public sealed record ClientConnectPrompt(string ClientName, string RedirectHostPort, string RequestedLocal, bool NameUnverified)
{
    public static ClientConnectPrompt From(ClientConnectRequest request)
    {
        var hostPort = Uri.TryCreate(request.RedirectUri, UriKind.Absolute, out var uri)
            ? (uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}")
            : "(invalid redirect address)";

        // The name is what the client says about itself. It is shown, and flagged, but never trusted as an identity.
        return new ClientConnectPrompt(
            request.ClientName,
            hostPort,
            request.RequestedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            NameUnverified: true);
    }
}
