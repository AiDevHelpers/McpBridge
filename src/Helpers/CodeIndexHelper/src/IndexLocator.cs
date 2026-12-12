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

    /// <param name="solutionPath">Path of the .sln or .slnx file.</param>
    /// <param name="indexDirectory">The configured IndexDirectory, or null for the default.</param>
    /// <param name="roots">The configured roots: a solution under one shares that root's database. Without a match the solution's own folder is the key.</param>
    public static string DatabasePath(string solutionPath, string? indexDirectory, IReadOnlyList<string>? roots = null)
    {
        solutionPath = MainEquivalent(solutionPath);
        var folder = roots?.Where(r => IsUnder(solutionPath, r)).OrderByDescending(r => r.Length).FirstOrDefault()
            ?? Path.GetDirectoryName(solutionPath) ?? solutionPath;
        return DatabasePathForFolder(folder, indexDirectory);
    }

    /// <summary>
    /// A solution in a linked worktree maps to the same file in the main worktree, so every worktree of a repository
    /// shares one database and unchanged files are indexed once. Other paths come back unchanged.
    /// </summary>
    public static string MainEquivalent(string solutionPath)
    {
        var folder = Path.GetDirectoryName(solutionPath);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return solutionPath;

        var top = GitRepo.TopLevel(folder);
        var main = top is null ? null : GitRepo.MainWorktree(top);
        if (top is null || main is null || string.Equals(Path.GetFullPath(top).TrimEnd('\\', '/'), main.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return solutionPath;

        return Path.GetFullPath(Path.Combine(main, Path.GetRelativePath(top, solutionPath)));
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
