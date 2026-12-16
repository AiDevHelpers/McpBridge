namespace AiDevHelpers.Common;

/// <summary>Finds any executable or file: PATH first, then fallback folders, then a search of the given roots. Roots that fail to read are skipped.</summary>
public static class ExecutableLocator
{
    public static string? Find(
        string fileName,
        string? pathVariable,
        Func<string, bool> exists,
        IEnumerable<string> fallbackFolders,
        IEnumerable<string> searchRoots,
        Func<string, string, IEnumerable<string>>? search = null)
    {
        var folders = (pathVariable ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(fallbackFolders);

        foreach (var folder in folders)
        {
            var candidate = Path.Combine(folder, fileName);
            if (exists(candidate))
            {
                return candidate;
            }
        }

        search ??= (root, name) => Directory.EnumerateFiles(root, name, SearchOption.AllDirectories);
        foreach (var root in searchRoots)
        {
            try
            {
                var hit = search(root, fileName).FirstOrDefault();
                if (hit is not null)
                {
                    return hit;
                }
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        return null;
    }
}
