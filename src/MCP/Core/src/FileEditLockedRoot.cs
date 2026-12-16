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
        if (toolName != "file_edit" || string.IsNullOrWhiteSpace(lockedRoot))
        {
            return null;
        }

        return arguments is not null && arguments.ContainsKey("root") ? null : lockedRoot;
    }
}
