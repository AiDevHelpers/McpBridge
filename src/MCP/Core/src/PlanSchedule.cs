using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Which plan units may run at the same time: the Depends and Concurrency line formats, the hash, the ready calculation and the start refusal.
/// No file reads or writes; PlanDocument does those.
/// </summary>
internal static class PlanSchedule
{
    internal const string DependsPrefix = "Depends: ";
    internal const string ConcurrencyPrefix = "Concurrency: ";
    private const string NoneWord = "none";
    internal const string StatusPending = "pending";
    internal const string StatusInProgress = "in progress";
    internal const string StatusDone = "done";
    internal const string StatusHeld = "held";

    /// <summary>One unit as the schedule sees it. DependsOn is the recorded Depends line, or null when the unit has none.</summary>
    internal readonly record struct Unit(int Number, string Title, string Status, string Body, IReadOnlyList<int>? DependsOn);

    /// <summary>The unit's dependencies for scheduling: its recorded Depends line under a current concurrency review, else every unit before it.</summary>
    internal static IReadOnlyList<int> EffectiveDependsOn(IReadOnlyList<Unit> units, int index, bool reviewed)
    {
        if (reviewed && units[index].DependsOn is { } recorded)
        {
            return recorded;
        }

        return units.Take(index).Select(unit => unit.Number).ToList();
    }

    /// <summary>The running unit numbers, the pending units that may start now (capped by the limit minus the running ones), and whether the plan is blocked.</summary>
    internal static (IReadOnlyList<int> Running, IReadOnlyList<Unit> Ready, bool Blocked) Compute(IReadOnlyList<Unit> units, bool reviewed, int limit)
    {
        var running = units.Where(unit => unit.Status == StatusInProgress).Select(unit => unit.Number).ToList();
        var done = units.Where(unit => unit.Status == StatusDone).Select(unit => unit.Number).ToHashSet();
        var capacity = Math.Max(0, limit - running.Count);
        var ready = new List<Unit>();
        var pendingLeft = false;
        for (var i = 0; i < units.Count; i++)
        {
            if (units[i].Status is StatusDone or StatusHeld or StatusInProgress)
            {
                continue;
            }

            pendingLeft = true;
            if (ready.Count < capacity && EffectiveDependsOn(units, i, reviewed).All(done.Contains))
            {
                ready.Add(units[i]);
            }
        }

        return (running, ready, ready.Count == 0 && running.Count == 0 && pendingLeft);
    }

    /// <summary>Null when the unit may move to in progress; otherwise the refusal that names the limit or the dependency.</summary>
    internal static string? StartRefusal(IReadOnlyList<Unit> units, int index, bool reviewed, int limit)
    {
        var unit = units[index];
        if (unit.Status == StatusInProgress)
        {
            return null;
        }

        var running = units.Where(other => other.Status == StatusInProgress && other.Number != unit.Number).Select(other => other.Number).ToList();
        if (running.Count >= limit)
        {
            return Strings.Format("PlanLimitReached", unit.Number, limit, string.Join(", ", running));
        }

        var done = units.Where(other => other.Status == StatusDone).Select(other => other.Number).ToHashSet();
        foreach (var dep in EffectiveDependsOn(units, index, reviewed))
        {
            if (!done.Contains(dep))
            {
                return Strings.Format("PlanDependencyNotDone", unit.Number, dep);
            }
        }

        return null;
    }

    /// <summary>Hash of every unit's number, title and body. Statuses and metadata lines do not count.</summary>
    internal static string Hash(IEnumerable<Unit> units)
    {
        var input = new StringBuilder();
        foreach (var unit in units)
        {
            input.Append(unit.Number).Append('\0').Append(unit.Title).Append('\0').Append(unit.Body).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString())))[..12].ToLowerInvariant();
    }

    /// <summary>The Depends line text: "Depends: none" or "Depends: 1, 2".</summary>
    internal static string FormatDependsLine(IReadOnlyList<int> dependsOn) =>
        DependsPrefix + (dependsOn.Count == 0 ? NoneWord : string.Join(", ", dependsOn));

    /// <summary>Reads a Depends line; null when the line is not one or its numbers do not parse.</summary>
    internal static IReadOnlyList<int>? ParseDependsLine(string line)
    {
        if (!line.StartsWith(DependsPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var value = line[DependsPrefix.Length..].Trim();
        if (value == NoneWord)
        {
            return new List<int>();
        }

        var numbers = new List<int>();
        foreach (var part in value.Split(','))
        {
            if (!int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return null;
            }

            numbers.Add(number);
        }

        return numbers;
    }
}
