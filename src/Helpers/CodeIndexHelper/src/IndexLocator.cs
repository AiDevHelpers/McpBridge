using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Where an index database lives: one file per solution folder, under the index directory.</summary>
public static class IndexLocator
{
    private const int HashLength = 12;

    /// <summary>The default index directory: %ProgramData%\AiDevHelpers\index.</summary>
    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "index");

    // Main-checkout paths git has already answered for: a later git failure must not move a solution to another file.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> MainPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="solutionPath">Path of the .sln or .slnx file. Each solution has its own database.</param>
    /// <param name="indexDirectory">The configured IndexDirectory, or null for the default.</param>
    public static string DatabasePath(string solutionPath, string? indexDirectory)
    {
        var main = MainEquivalent(solutionPath);
        return FileFor(main, Path.GetFileNameWithoutExtension(main), indexDirectory);
    }

    /// <summary>
    /// A solution in a linked worktree maps to the same solution in the main checkout, so every worktree of a repository
    /// shares its database. A submodule follows its superproject. Other paths come back unchanged.
    /// </summary>
    public static string MainEquivalent(string solutionPath)
    {
        if (MainPaths.TryGetValue(solutionPath, out var known))
            return known;

        var folder = Path.GetDirectoryName(solutionPath);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return solutionPath;

        var top = GitRepo.TopLevel(folder);
        var main = top is null ? null : MainTopLevel(top);
        if (top is null || main is null)
            return solutionPath;

        var result = Path.GetFullPath(Path.Combine(main, Path.GetRelativePath(top, solutionPath)));
        MainPaths[solutionPath] = result;
        return result;
    }

    // For a submodule `git worktree list` names its folder under .git, so it is placed inside the superproject's main checkout.
    private static string? MainTopLevel(string top)
    {
        var parent = GitRepo.Superproject(top);
        if (parent is null)
            return GitRepo.MainWorktree(top);

        var mainParent = MainTopLevel(parent);
        return mainParent is null ? null : Path.GetFullPath(Path.Combine(mainParent, Path.GetRelativePath(parent, top)));
    }

    private static string FileFor(string key, string label, string? indexDirectory)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.TrimEnd('\\', '/').ToLowerInvariant())))[..HashLength].ToLowerInvariant();
        var safe = new string(label.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return Path.Combine(string.IsNullOrWhiteSpace(indexDirectory) ? DefaultDirectory : indexDirectory, $"{safe}-{hash}.db");
    }

    /// <summary>The database of a root (or any folder) directly.</summary>
    public static string DatabasePathForFolder(string folder, string? indexDirectory)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.TrimEnd('\\', '/').ToLowerInvariant())))[..HashLength].ToLowerInvariant();
        var label = Path.GetFileName(folder.TrimEnd('\\', '/'));
        var safe = new string(label.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return Path.Combine(string.IsNullOrWhiteSpace(indexDirectory) ? DefaultDirectory : indexDirectory, $"{safe}-{hash}.db");
    }

    /// <summary>True when <paramref name="path"/> is the folder itself or inside it.</summary>
    public static bool IsUnder(string path, string folder)
    {
        var trimmed = folder.TrimEnd('\\', '/');
        return path.StartsWith(trimmed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(trimmed + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || path.Equals(trimmed, StringComparison.OrdinalIgnoreCase);
    }
}
