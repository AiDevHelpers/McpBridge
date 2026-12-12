namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Finds the solutions under a root folder. Submodule folders are ordinary folders here, so their solutions count as part of the tree.</summary>
public static class RootScanner
{
    public static IReadOnlyList<string> FindSolutions(string root)
    {
        var result = new List<string>();
        if (!Directory.Exists(root))
            return result;

        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    var extension = Path.GetExtension(file);
                    if (extension.Equals(".sln", StringComparison.OrdinalIgnoreCase) || extension.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
                        result.Add(file);
                }

                foreach (var sub in Directory.EnumerateDirectories(folder))
                {
                    if (!SolutionReader.SkippedFolders.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase))
                        pending.Push(sub);
                }
            }
            catch (UnauthorizedAccessException)
            {
                // A folder this account cannot read has no solutions we can index.
            }
            catch (IOException)
            {
                // The folder went away during the scan.
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }
}
