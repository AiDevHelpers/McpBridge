using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// On a locked toolset, a file_edit (or its plan) that names no root plans in the locked repo. An explicit root is left alone: the
/// approval gate asks for a root outside the approval roots.
/// </summary>
public static class FileEditLockedRoot
{
    /// <summary>The root to add to the arguments, or null when nothing is added.</summary>
    public static string? RootToInject(string? toolName, IDictionary<string, JsonElement>? arguments, string? lockedRoot)
    {
        if (toolName is not ("file_edit" or "file_read") || string.IsNullOrWhiteSpace(lockedRoot))
        {
            return null;
        }

        // A root that is absent, null or blank counts as omitted; a passed root is never overwritten.
        return arguments is not null && arguments.TryGetValue("root", out var root) && root.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(root.GetString())
            ? null
            : lockedRoot;
    }
}
