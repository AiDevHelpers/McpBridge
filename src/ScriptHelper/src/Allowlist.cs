using System.Text;
using System.Text.RegularExpressions;

namespace AiDevHelpers.ScriptHelper.Core;

public static class Allowlist
{
    // Characters a '*' must never match: quotes, shell metacharacters, line breaks.
    private const string ShellMeta = "\"'`;|&$<>()\r\n";

    public static Decision Evaluate(
        IEnumerable<AllowlistEntry> entries,
        string relativePath,
        IReadOnlyList<string> args,
        string? tokenBase = null)
    {
        var path = relativePath.Replace('\\', '/');
        var pathMatched = false;

        foreach (var entry in entries)
        {
            if (!GlobMatch(entry.Path.Replace('\\', '/'), path, excludeSlash: true))
                continue;

            pathMatched = true;

            if (ArgsMatch(entry.Args, args, tokenBase))
                return new Decision(true, $"allowed by entry '{entry.Path}'");
        }

        return pathMatched
            ? new Decision(false, "arguments do not match any allowed entry")
            : new Decision(false, "script is not in the allowlist");
    }

    /// <summary>
    /// The pins the repo's .aidevhelpers/elevated.json declares for a script, or null when there are none or the manifest does not parse. Read from the
    /// project root, never from a staged copy, so the fingerprint is the same at approval, at staging and at the staged check.
    /// </summary>
    public static IReadOnlyList<string>? PinsFor(string projectRoot, string relativePath)
    {
        try
        {
            var manifest = ManifestParser.Parse(File.ReadAllText(ManifestParser.PathIn(projectRoot)));
            if (!manifest.Ok)
                return null;

            var path = relativePath.Replace('\\', '/');
            return manifest.Entries
                .FirstOrDefault(e => GlobMatch(e.Path.Replace('\\', '/'), path, excludeSlash: true))?
                .Pins;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>True when the path matches any entry, ignoring arguments. Used at approval time.</summary>
    public static bool IsPathListed(IEnumerable<AllowlistEntry> entries, string relativePath)
    {
        var path = relativePath.Replace('\\', '/');
        return entries.Any(e => GlobMatch(e.Path.Replace('\\', '/'), path, excludeSlash: true));
    }

    // The manifest token for the admin-only staging folder. Expanded to tokenBase\AiDevHelpersStaging only when the whole pattern equals it.
    private const string StagingToken = "%ProgramData%\\AiDevHelpersStaging";

    private static bool ArgsMatch(IReadOnlyList<string>? patterns, IReadOnlyList<string> args, string? tokenBase)
    {
        if (patterns is null)
            return args.Count == 0;

        if (patterns.Count != args.Count)
            return false;

        for (var i = 0; i < patterns.Count; i++)
        {
            if (!ArgMatch(patterns[i], args[i], tokenBase))
                return false;
        }

        return true;
    }

    private static bool ArgMatch(string pattern, string value, string? tokenBase)
    {
        if (tokenBase is not null && string.Equals(pattern, StagingToken, StringComparison.Ordinal))
        {
            var expanded = Path.Combine(tokenBase, "AiDevHelpersStaging").TrimEnd('\\');
            return string.Equals(value.TrimEnd('\\'), expanded, StringComparison.OrdinalIgnoreCase);
        }

        return GlobMatch(pattern, value, excludeSlash: false);
    }

    private static bool GlobMatch(string pattern, string value, bool excludeSlash)
    {
        var excluded = excludeSlash ? ShellMeta + "/" : ShellMeta;
        var sb = new StringBuilder("^");

        foreach (var c in pattern)
        {
            if (c == '*')
                sb.Append("[^").Append(Regex.Escape(excluded)).Append("]*");
            else
                sb.Append(Regex.Escape(c.ToString()));
        }

        sb.Append('$');
        return Regex.IsMatch(value, sb.ToString(), RegexOptions.CultureInvariant);
    }
}
