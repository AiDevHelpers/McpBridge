namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>The few git reads the indexer needs. Every call returns null or nothing when the folder is not in a git work tree.</summary>
internal static class GitRepo
{
    public static string? Head(string folder) => Try(() => GitHistoryCaseBuilder.RunGit(folder, "rev-parse", "HEAD").Trim());

    public static string? TopLevel(string folder) => Try(() => Path.GetFullPath(GitHistoryCaseBuilder.RunGit(folder, "rev-parse", "--show-toplevel").Trim()));

    /// <summary>Full paths of the files that differ between two commits, renames listed as a delete and an add.</summary>
    public static IReadOnlyList<string> ChangedFiles(string topLevel, string oldHead, string newHead)
    {
        var output = Try(() => GitHistoryCaseBuilder.RunGit(topLevel, "diff", "--name-only", "--no-renames", oldHead, newHead));
        return output is null
            ? []
            : output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => Path.GetFullPath(Path.Combine(topLevel, p))).ToList();
    }

    private static string? Try(Func<string> run)
    {
        try
        {
            return run();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
