using System.Text.RegularExpressions;

namespace AiDevHelpers.Helpers.LocalizationHelper;

/// <summary>A problem in a Strings.resx. <see cref="Kind"/> is "duplicate", "missing" (used in code, not in the resx) or "unused".</summary>
public sealed record ResxFinding(string Resx, string Kind, string Key);

/// <summary>
/// Checks every Resources/Strings.resx under a folder against the code. "missing" compares the whole keys passed straight to Strings.Get and
/// Strings.Format in the .cs files beside the resx. "unused" is wider, because a key may be picked by a condition, a switch or a table, built
/// from a prefix, or used by another project: a key is unused only when no .cs or plugin.xml file under the root, tests aside, names it and no prefix fits it.
/// </summary>
public static partial class ResxChecker
{
    /// <summary>What one .cs file says about keys: whole keys passed to Strings, prefixes of built keys, and every literal that could be a key.</summary>
    private sealed record SourceKeys(string Path, bool IsTest, IReadOnlyList<string> Keys, IReadOnlyList<string> Prefixes, IReadOnlyList<string> Literals);

    public static IReadOnlyList<ResxFinding> Check(string root)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException(Strings.Format("FolderNotFound", root));
        }

        var fullRoot = Path.GetFullPath(root);
        var sources = ReadSources(fullRoot);
        var literals = sources.Where(s => !s.IsTest).SelectMany(s => s.Literals).ToHashSet(StringComparer.Ordinal);
        var findings = new List<ResxFinding>();
        foreach (var resx in Directory.EnumerateFiles(fullRoot, "Strings.resx", SearchOption.AllDirectories))
        {
            var relativeResx = Path.GetRelativePath(fullRoot, resx);
            if (StringScanner.InBuildFolder(relativeResx))
            {
                continue;
            }

            var projectDir = Path.GetDirectoryName(Path.GetDirectoryName(resx))! + Path.DirectorySeparatorChar;
            var project = sources.Where(s => s.Path.StartsWith(projectDir, StringComparison.OrdinalIgnoreCase)).ToList();
            var used = project.SelectMany(s => s.Keys).ToHashSet(StringComparer.Ordinal);
            var prefixes = project.SelectMany(s => s.Prefixes).ToHashSet(StringComparer.Ordinal);
            var names = DataName().Matches(File.ReadAllText(resx)).Select(m => m.Groups["name"].Value).ToList();
            var known = names.ToHashSet(StringComparer.Ordinal);

            findings.AddRange(names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => new ResxFinding(relativeResx, "duplicate", g.Key)));
            findings.AddRange(used.Where(k => !known.Contains(k)).Order().Select(k => new ResxFinding(relativeResx, "missing", k)));
            findings.AddRange(known
                .Where(k => !used.Contains(k) && !literals.Contains(k) && !prefixes.Any(p => k.StartsWith(p, StringComparison.Ordinal)))
                .Order()
                .Select(k => new ResxFinding(relativeResx, "unused", k)));
        }

        return findings;
    }

    private static List<SourceKeys> ReadSources(string fullRoot)
    {
        // A plugin.xml names its display text by key (DisplayNameKey).
        var files = Directory.EnumerateFiles(fullRoot, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(fullRoot, "plugin.xml", SearchOption.AllDirectories));
        var sources = new List<SourceKeys>();
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(fullRoot, file);
            if (StringScanner.InBuildFolder(relative))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            sources.Add(new SourceKeys(file, InTestFolder(relative), KeysIn(StringsKey(), text), KeysIn(StringsPrefix(), text), KeysIn(KeyLiteral(), text)));
        }

        return sources;
    }

    private static List<string> KeysIn(Regex pattern, string text) => pattern.Matches(text).Select(m => m.Groups["key"].Value).ToList();

    private static bool InTestFolder(string relative) =>
        relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("tests", StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"<data name=""(?<name>[^""]+)""")]
    private static partial Regex DataName();

    // The literal must be the whole argument: "State" + name is a prefix, not a key.
    [GeneratedRegex(@"Strings\.(?:Get|Format)\(""(?<key>[A-Za-z0-9_]+)""\s*[,)]")]
    private static partial Regex StringsKey();

    [GeneratedRegex(@"Strings\.(?:Get|Format)\((?:""(?<key>[A-Za-z0-9_]+)""\s*\+|\$""(?<key>[A-Za-z0-9_]+)\{)")]
    private static partial Regex StringsPrefix();

    [GeneratedRegex(@"""(?<key>[A-Za-z0-9_]+)""")]
    private static partial Regex KeyLiteral();
}
