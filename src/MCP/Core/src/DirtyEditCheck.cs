using System.Text.Json;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Refuses a .NET rename when the IDE's unsaved-edit reply is from an older bridge (no <c>dirtyDocuments/2</c> capability),
/// failed, or names a planned file as dirty. Only the IDE the preferred-IDE setting resolves to is passed in.
/// </summary>
public static class DirtyEditCheck
{
    private const string RequiredCapability = "dirtyDocuments/2";

    public static string? Refusal(IReadOnlyList<string> planned, string ide, string replyJson)
    {
        using var doc = JsonDocument.Parse(replyJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean() || !root.TryGetProperty("result", out var result))
        {
            return Strings.Format("DirtyCheckNoReply", ide);
        }

        if (!result.TryGetProperty("capability", out var capability) || capability.GetString() != RequiredCapability)
        {
            return Strings.Format("DirtyCheckTooOld", ide);
        }

        var plannedFull = planned.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (result.TryGetProperty("documents", out var documents))
        {
            foreach (var document in documents.EnumerateArray())
            {
                var file = document.GetProperty("file").GetString();
                if (file is not null && plannedFull.Contains(Path.GetFullPath(file)))
                {
                    return Strings.Format("DirtyCheckUnsavedEdits", Path.GetFileName(file), ide);
                }
            }
        }

        return null;
    }
}
