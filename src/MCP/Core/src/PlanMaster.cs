using System.Text.RegularExpressions;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Links a child plan to its master. The child names its master and its dependencies in its header (<c>Master: name</c>,
/// <c>Depends on: a, b</c>); the master has a <c>Child: name</c> line for each child, with <c>; Depends on: a, b</c> when the child has
/// dependencies. Every load checks that the two agree, and refuses the load when they do not.
/// </summary>
internal static class PlanMaster
{
    private static readonly Regex MasterLine = new(@"^Master: (.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex DependsLine = new(@"^Depends on: (.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex ChildLine = new(@"^Child: ([^;]+?)\s*(?:;\s*Depends on: (.*))?$", RegexOptions.CultureInvariant);

    /// <summary>Null when the plan is not a child, or its master lists it with the same dependencies; otherwise the reason to refuse the load.</summary>
    internal static string? Check(string root, string name, string text)
    {
        var header = HeaderLines(text);
        var masterLine = header.Select(line => MasterLine.Match(line)).FirstOrDefault(match => match.Success);
        if (masterLine is null)
        {
            return null;
        }

        var master = masterLine.Groups[1].Value.Trim();
        if (master == name)
        {
            return Strings.Format("PlanMasterSelf", name);
        }

        if (!PlanDocument.Valid(master, out var error))
        {
            return error;
        }

        var masterPath = PlanDocument.PathFor(root, master);
        if (!File.Exists(masterPath))
        {
            return Strings.Format("PlanMasterMissing", master, name, masterPath);
        }

        var entry = File.ReadAllLines(masterPath)
            .Select(line => ChildLine.Match(line.TrimEnd('\r')))
            .FirstOrDefault(match => match.Success && match.Groups[1].Value.Trim() == name);
        if (entry is null)
        {
            return Strings.Format("PlanMasterNotListed", master, name);
        }

        var mine = DependsOf(header);
        var theirs = Names(entry.Groups[2].Value);
        if (!mine.SequenceEqual(theirs))
        {
            return Strings.Format("PlanDependsMismatch", name, string.Join(", ", mine), master, string.Join(", ", theirs));
        }

        return null;
    }

    // The lines before the first unit: the plan's header. Unit bodies can mention "Depends on" without it being a link.
    private static IEnumerable<string> HeaderLines(string text)
    {
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.StartsWith("### Unit ", StringComparison.Ordinal))
            {
                yield break;
            }

            yield return raw;
        }
    }

    private static IReadOnlyList<string> DependsOf(IEnumerable<string> header)
    {
        var line = header.Select(h => DependsLine.Match(h)).FirstOrDefault(match => match.Success);
        return Names(line?.Groups[1].Value ?? string.Empty);
    }

    // Sorted, trimmed and without duplicates, so the order in either file does not matter.
    private static IReadOnlyList<string> Names(string list) =>
        list.Split(',').Select(part => part.Trim()).Where(part => part.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
}
