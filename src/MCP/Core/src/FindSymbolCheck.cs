using System.Text.Json;


namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Refuses a rename lookup when a bridge's findSymbol reply is from an older bridge: an error (such as an unknown action), or a
/// reply without the <c>findSymbol/1</c> capability marker. A reply with the marker is accepted, including <c>stale</c>, which
/// the caller reports.
/// </summary>
public static class FindSymbolCheck
{
    private const string RequiredCapability = "findSymbol/1";

    public static string? Refusal(string ide, string replyJson)
    {
        using var doc = JsonDocument.Parse(replyJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean() || !root.TryGetProperty("result", out var result))
        {
            return Strings.Format("FindSymbolTooOld", ide);
        }

        if (!result.TryGetProperty("capability", out var capability) || capability.GetString() != RequiredCapability)
        {
            return Strings.Format("FindSymbolTooOld", ide);
        }

        return null;
    }
}
