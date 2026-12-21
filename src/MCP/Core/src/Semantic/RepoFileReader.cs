using AiDevHelpers.Data.Core;

namespace AiDevHelpers.MCP.Core.Semantic;

/// <summary>Reads the text files of a repo for the semantic index: skips build and VCS folders, binaries and large files.</summary>
public static class RepoFileReader
{
    public const long MaxFileBytes = 512 * 1024;

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".aidevhelpers", ".vs", "bin", "obj", "node_modules", "packages", "TestResults",
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".slnx", ".sln", ".props", ".targets", ".ts", ".tsx", ".js", ".jsx", ".json", ".md",
        ".txt", ".xml", ".yml", ".yaml", ".ps1", ".psm1", ".py", ".sh", ".css", ".html", ".razor", ".sql",
        ".toml", ".go", ".rs", ".java", ".kt", ".xaml", ".resx", ".ini", ".config", ".cmd", ".bat",
    };

    public static IReadOnlyList<SourceFile> Read(string root)
    {
        string full = Path.GetFullPath(root);
        var files = new List<SourceFile>();
        var pending = new Stack<string>();
        pending.Push(full);
        while (pending.Count > 0)
        {
            string dir = pending.Pop();
            foreach (string sub in Directory.EnumerateDirectories(dir))
            {
                if (!SkippedFolders.Contains(Path.GetFileName(sub)))
                {
                    pending.Push(sub);
                }
            }

            foreach (string file in Directory.EnumerateFiles(dir))
            {
                if (!TextExtensions.Contains(Path.GetExtension(file)) || new FileInfo(file).Length > MaxFileBytes)
                {
                    continue;
                }

                byte[] bytes = File.ReadAllBytes(file);
                if (Array.IndexOf(bytes, (byte)0) >= 0)
                {
                    continue;
                }

                files.Add(new SourceFile(Path.GetRelativePath(full, file).Replace('\\', '/'), System.Text.Encoding.UTF8.GetString(bytes)));
            }
        }

        files.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
        return files;
    }
}
