using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Decides whether a dangerous tool call needs the person's yes on the tray. A call that only touches paths inside a workspace root
/// runs without a prompt. A call that reaches outside every root, names no path it can check, or runs code, still asks (fail closed).
/// Pure, so it is tested without a server.
/// </summary>
public static class ApprovalScope
{
    /// <summary>Tools that run code, processes or containers. They always ask, whatever paths they name.</summary>
    public static readonly string[] CodeExecution =
    [
        "script_run", "run_elevated_script", "secret_run", "container_exec", "container_start", "process_kill", "terminal_session", "wsl_do", "wsl_run",
        "run_tests", "test_affected", "test_watch", "live_test_start", "build_watch", "build_env", "ide_start_debugging", "ide_evaluate",
    ];

    /// <summary>Argument names that carry a file or folder path.</summary>
    public static readonly string[] PathKeys =
    [
        "path", "file", "filePath", "folder", "directory", "root", "target", "fullPath", "sourcePath", "destinationPath", "destination", "source",
    ];

    /// <summary>
    /// True when the call must ask the tray. Inside our workspace roots it runs. Inside the folders Claude Code allows it runs only once
    /// the person has said yes (claudeAllowed). Anything else asks.
    /// </summary>
    public static bool NeedsPrompt(string? toolName, string? argumentsJson, IReadOnlyList<string> ourRoots, IReadOnlyList<string> claudeRoots, bool claudeAllowed)
    {
        if (toolName is null || ourRoots.Count + claudeRoots.Count == 0 || CodeExecution.Contains(toolName, StringComparer.Ordinal))
        {
            return true;
        }

        var paths = PathsIn(argumentsJson);
        if (paths.Count == 0)
        {
            return true;
        }

        return paths.Any(path => !ourRoots.Any(root => Inside(path, root))
            && !(claudeAllowed && claudeRoots.Any(root => Inside(path, root))));
    }

    /// <summary>True when a call would need Claude Code's folders to be allowed: some path is inside them and none is outside all roots.</summary>
    public static bool NeedsClaudeFolders(string? argumentsJson, IReadOnlyList<string> ourRoots, IReadOnlyList<string> claudeRoots)
    {
        var paths = PathsIn(argumentsJson);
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
    public static IReadOnlyList<string> PathsIn(string? argumentsJson)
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
                    found.Add(Resolve(property.Value.GetString()!));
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
        var fullRoot = Resolve(root).TrimEnd('\\', '/');
        var fullPath = Resolve(path);
        if (string.Equals(fullPath.TrimEnd('\\', '/'), fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(fullRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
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
