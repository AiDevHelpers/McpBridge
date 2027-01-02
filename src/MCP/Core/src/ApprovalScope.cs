using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Decides whether a dangerous tool call needs the person's yes on the tray. A call that only touches paths inside a workspace root
/// runs without a prompt. A call that reaches outside every root, names no path it can check, or runs code, still asks (fail closed).
/// Pure, so it is tested without a server.
/// </summary>
public static class ApprovalScope
{
    /// <summary>Argument names that carry a file or folder path.</summary>
    public static readonly string[] PathKeys =
    [
        "path", "file", "filePath", "folder", "directory", "root", "target", "fullPath", "sourcePath", "destinationPath", "destination", "source",
        "repoPath", "solutionPath", "projectRoot", "workspaceRoot",
    ];

    /// <summary>
    /// True when the call must ask the tray. A High, Critical or unknown tool always asks. A Low tool asks only when it runs elevated or names
    /// a path outside our workspace roots; the folders Claude Code allows count once the person has said yes (claudeAllowed).
    /// </summary>
    public static bool GateAsks(string? toolName, string? argumentsJson, IReadOnlyList<string> ourRoots, IReadOnlyList<string> claudeRoots, bool claudeAllowed)
    {
        if (ToolClassification.RequiresApproval(toolName))
        {
            return true;
        }

        // file_read and file_edit are Low or unlevelled, but they reach files: a path outside our roots asks.
        if (PathGated(toolName))
        {
            // A file path that is named inside a root but leads out through a link is refused by the path guard itself, so it is not a prompt.
            var files = GatedPaths(argumentsJson, includeRoot: false);
            return GatedPaths(argumentsJson).Any(path => !ourRoots.Any(root => Inside(path, root))
                && !(claudeAllowed && claudeRoots.Any(root => Inside(path, root)))
                && !(files.Contains(path) && ourRoots.Any(root => LinksOut(path, root))));
        }

        if (!ToolClassification.IsDangerous(toolName))
        {
            return false;
        }

        return RunsElevated(toolName, argumentsJson)
            || PathsIn(argumentsJson, checkableOnly: true).Any(path => !ourRoots.Any(root => Inside(path, root))
                && !(claudeAllowed && claudeRoots.Any(root => Inside(path, root))));
    }

    /// <summary>
    /// True when the gate has to look at a call: a dangerous or unknown tool, or a safe one that <see cref="RaisesToHigh"/> for this call.
    /// </summary>
    public static bool GateLooksAt(string? toolName, string argumentsJson) =>
        ToolClassification.RequiresApproval(toolName) || ToolClassification.IsDangerous(toolName) || RaisesToHigh(toolName, argumentsJson);

    /// <summary>True when this call asks at High although its tool is lower: an elevated script, or a confirm that deletes or force pushes.</summary>
    public static bool RaisesToHigh(string? toolName, string argumentsJson) =>
        !ToolClassification.RequiresApproval(toolName)
        && (RunsElevated(toolName, argumentsJson) || AiDevHelpers.MCP.Core.Tools.SourceControlTools.ConfirmNeedsHigh(toolName, argumentsJson));

    /// <summary>True for a tool whose path arguments are checked against our roots (file_read and file_edit).</summary>
    public static bool PathGated(string? toolName) => toolName is "file_read" or "file_edit";

    /// <summary>
    /// The full paths a path-gated call reaches: filePath, targetFilePath and backupPath. A relative one is joined with the call's root
    /// argument, so it is checked where the tool will act, not against the server's current folder.
    /// </summary>
    /// <summary>The file a path-gated call acts on, shown as the prompt's target (the resolved full path). Empty when the call names none.</summary>
    public static string TargetPathOf(string? argumentsJson) =>
        GatedPaths(argumentsJson, includeRoot: false).FirstOrDefault() ?? string.Empty;

    public static IReadOnlyList<string> GatedPaths(string? argumentsJson, bool includeRoot = true)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return found;
        }

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return found;
            }

            var root = doc.RootElement.TryGetProperty("root", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            // The root itself is checked too: a root outside our roots asks, even when the files under it would not.
            if (includeRoot && !string.IsNullOrWhiteSpace(root))
            {
                found.Add(Resolve(root));
            }

            foreach (var key in new[] { "filePath", "targetFilePath", "backupPath" })
            {
                if (doc.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    var text = value.GetString()!;
                    found.Add(Resolve(!Path.IsPathRooted(text) && !string.IsNullOrWhiteSpace(root) ? Path.Combine(root, text) : text));
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable call names no checkable path: it keeps asking.
            found.Add("\u0000unreadable");
        }

        return found;
    }

    /// <summary>True for a script_run call that asks to run elevated.</summary>
    public static bool RunsElevated(string? toolName, string? argumentsJson)
    {
        if (toolName != "script_run" || string.IsNullOrWhiteSpace(argumentsJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("elevated", out var elevated) && elevated.ValueKind != JsonValueKind.False;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    /// <summary>True when a call would need Claude Code's folders to be allowed: some path is inside them and none is outside all roots.</summary>
    public static bool NeedsClaudeFolders(string? argumentsJson, IReadOnlyList<string> ourRoots, IReadOnlyList<string> claudeRoots) =>
        NeedsClaudeFolders(null, argumentsJson, ourRoots, claudeRoots);

    /// <summary>As above, for a tool: a path-gated tool (file_read, file_edit) is checked on the paths it acts on, so a rollback's target counts.</summary>
    public static bool NeedsClaudeFolders(string? toolName, string? argumentsJson, IReadOnlyList<string> ourRoots, IReadOnlyList<string> claudeRoots)
    {
        var paths = PathGated(toolName) ? GatedPaths(argumentsJson) : PathsIn(argumentsJson);
        return paths.Count > 0
            && paths.All(path => ourRoots.Any(root => Inside(path, root)) || claudeRoots.Any(root => Inside(path, root)))
            && paths.Any(path => !ourRoots.Any(root => Inside(path, root)));
    }

    /// <summary>
    /// The repo folders plus their worktree folders. A worktree sits next to its repo as "&lt;repo&gt;-wt" (the layout the git worktree
    /// workflow uses), so it is treated as a root of its own without a prompt.
    /// </summary>
    public static IReadOnlyList<string> WithWorktreeRoots(IEnumerable<string> repoRoots)
    {
        var all = new List<string>();
        foreach (var repo in repoRoots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(Resolve))
        {
            all.Add(repo);
            var trimmed = repo.TrimEnd('\\', '/');
            var parent = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrEmpty(parent))
            {
                all.Add(Path.Combine(parent, Path.GetFileName(trimmed) + "-wt"));
            }
        }

        return all;
    }

    /// <summary>The path-valued arguments of a call, resolved to full paths. A value that cannot be resolved is returned as-is, so it stays outside.</summary>
    public static IReadOnlyList<string> PathsIn(string? argumentsJson, bool checkableOnly = false)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return found;
        }

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return found;
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String && PathKeys.Contains(property.Name, StringComparer.Ordinal))
                {
                    var value = property.Value.GetString()!;
                    // A relative value is read against the tool's own root, unless it climbs out with "..".
                    if (!checkableOnly || Path.IsPathRooted(value) || value.Contains("..", StringComparison.Ordinal))
                    {
                        found.Add(Resolve(value));
                    }
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable call names no checkable path: it keeps asking.
        }

        return found;
    }

    /// <summary>The saved answer to "trust Claude Code's folders?". False until the person has said yes; a missing or unreadable file is no.</summary>
    public static bool ClaudeFoldersAllowed()
    {
        try
        {
            var path = ClaudeFoldersFile();
            return File.Exists(path) && System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("allowed").GetBoolean();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Saves the person's answer to "trust Claude Code's folders?".</summary>
    public static void RememberClaudeFolders(bool allowed)
    {
        try
        {
            var path = ClaudeFoldersFile();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new { allowed }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not saved: the next such call asks again.
        }
    }

    private static string ClaudeFoldersFile() =>
        Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath(), "AiDevHelpers", "approval", "claude-folders.json");

    /// <summary>
    /// The folders Claude Code is allowed to use: permissions.additionalDirectories in its settings file. Read grants such as
    /// Read(//c/Users/x/**) are not used: they would make a whole profile a workspace. A missing or unreadable file gives none.
    /// </summary>
    public static IReadOnlyList<string> RootsFromClaudeSettings(string settingsPath)
    {
        var roots = new List<string>();
        try
        {
            if (!File.Exists(settingsPath))
            {
                return roots;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            if (doc.RootElement.TryGetProperty("permissions", out var permissions)
                && permissions.TryGetProperty("additionalDirectories", out var directories)
                && directories.ValueKind == JsonValueKind.Array)
            {
                roots.AddRange(directories.EnumerateArray()
                    .Where(d => d.ValueKind == JsonValueKind.String)
                    .Select(d => d.GetString()!)
                    .Where(d => d.Length > 0));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // No readable settings means no extra roots: the stricter answer.
        }

        return roots;
    }

    /// <summary>True when the path is the root or sits under it. A prefix match must end on a separator, so "C:\src\app2" is not under "C:\src\app".</summary>
    public static bool Inside(string path, string root)
    {
        // Links are followed on both sides, so a junction inside a root that points outside is not inside it, and a link inside a root that points outside is not inside it.
        var fullRoot = AiDevHelpers.Common.WorkspacePathGuard.RealPath(Resolve(root)).TrimEnd('\\', '/');
        var fullPath = AiDevHelpers.Common.WorkspacePathGuard.RealPath(Resolve(path));
        if (string.Equals(fullPath.TrimEnd('\\', '/'), fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(fullRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the path is named under the root (by its text) but its real location is outside the root, because a link leads out.</summary>
    public static bool LinksOut(string path, string root)
    {
        var lexicalRoot = Resolve(root).TrimEnd('\\', '/');
        var lexicalPath = Resolve(path);
        var under = lexicalPath.StartsWith(lexicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || lexicalPath.StartsWith(lexicalRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        return under && !Inside(path, root);
    }

    // Full path with "..", "." and relative parts resolved. A path that cannot be resolved is kept as written, so it is not inside a root.
    private static string Resolve(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
