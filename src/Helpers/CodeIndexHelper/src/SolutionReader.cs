using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Reads project and source file lists from .sln, .slnx and SDK-style .csproj files without MSBuild.</summary>
internal static partial class SolutionReader
{
    internal static readonly string[] SkippedFolders = ["bin", "obj", "node_modules", ".git", ".vs"];

    [GeneratedRegex("^Project\\(\"[^\"]*\"\\)\\s*=\\s*\"[^\"]*\"\\s*,\\s*\"(?<path>[^\"]+\\.csproj)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex SlnProject();

    public static IReadOnlyList<string> ReadProjects(string solutionPath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(solutionPath))!;
        var text = File.ReadAllText(solutionPath);
        var relative = solutionPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
            ? XDocument.Parse(text).Descendants("Project").Select(p => (string?)p.Attribute("Path")).OfType<string>()
            : SlnProject().Matches(text).Select(m => m.Groups["path"].Value);

        return relative
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetFullPath(Path.Combine(folder, p.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar))))
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Every .cs file and appsettings.json under the project folder, minus bin, obj and similar. Explicit Compile items are not read (L0 and L1 do not use MSBuild).</summary>
    public static IReadOnlyList<string> ReadSourceFiles(string projectPath)
    {
        var root = Path.GetDirectoryName(projectPath)!;
        var result = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase))
                    result.Add(file);
            }

            foreach (var sub in Directory.EnumerateDirectories(folder))
            {
                var name = Path.GetFileName(sub);
                if (!SkippedFolders.Contains(name, StringComparer.OrdinalIgnoreCase))
                    pending.Push(sub);
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }
}
