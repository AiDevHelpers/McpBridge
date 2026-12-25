using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// The concurrency reply: a JSON array of {unit, dependsOn}, optionally in a Markdown code fence. It is read into entries, then checked against the plan.
/// No file reads or writes; PlanDocument records what this accepts.
/// </summary>
internal static class PlanConcurrencyReply
{
    /// <summary>
    /// Reads and checks the reply. Entries for done units are ignored. On success, dependsOn holds the sorted, distinct dependencies of every unit not done.
    /// </summary>
    internal static bool TryParse(string? reply, IReadOnlyList<int> units, IReadOnlySet<int> notDone, out Dictionary<int, IReadOnlyList<int>> dependsOn, out string error)
    {
        dependsOn = new Dictionary<int, IReadOnlyList<int>>();
        return TryRead(reply, out var entries, out error) && Check(entries, units, notDone, dependsOn, out error);
    }

    /// <summary>Reads the JSON into {unit, dependsOn} entries. Any shape or type error is the format error.</summary>
    private static bool TryRead(string? reply, out List<(int Unit, List<int> DependsOn)> entries, out string error)
    {
        entries = new List<(int Unit, List<int> DependsOn)>();
        error = string.Empty;
        var format = Strings.Get("PlanConcurrencyFormat");
        try
        {
            using var doc = JsonDocument.Parse(Unfence(reply ?? string.Empty));
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                error = format;
                return false;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!TryReadEntry(item, out var entry))
                {
                    error = format;
                    return false;
                }

                entries.Add(entry);
            }
        }
        catch (JsonException)
        {
            error = format;
            return false;
        }

        return true;
    }

    private static bool TryReadEntry(JsonElement item, out (int Unit, List<int> DependsOn) entry)
    {
        entry = default;
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("unit", out var unitElement) || unitElement.ValueKind != JsonValueKind.Number || !unitElement.TryGetInt32(out var unit)
            || !item.TryGetProperty("dependsOn", out var listElement) || listElement.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var deps = new List<int>();
        foreach (var dep in listElement.EnumerateArray())
        {
            if (dep.ValueKind != JsonValueKind.Number || !dep.TryGetInt32(out var number))
            {
                return false;
            }

            deps.Add(number);
        }

        entry = (unit, deps);
        return true;
    }

    /// <summary>Checks the entries against the plan's units and fills dependsOn for the units not done. Returns false with the error for the first rule broken.</summary>
    private static bool Check(IReadOnlyList<(int Unit, List<int> DependsOn)> entries, IReadOnlyList<int> units, IReadOnlySet<int> notDone, Dictionary<int, IReadOnlyList<int>> dependsOn, out string error)
    {
        error = string.Empty;
        var listed = new HashSet<int>();
        foreach (var (unit, _) in entries)
        {
            if (!units.Contains(unit))
            {
                error = Strings.Format("PlanConcurrencyUnknown", unit);
                return false;
            }

            if (!listed.Add(unit))
            {
                error = Strings.Format("PlanConcurrencyDuplicate", unit);
                return false;
            }
        }

        foreach (var number in units.Where(notDone.Contains))
        {
            if (!listed.Contains(number))
            {
                error = Strings.Format("PlanConcurrencyMissing", number);
                return false;
            }
        }

        foreach (var (unit, deps) in entries.Where(entry => notDone.Contains(entry.Unit)))
        {
            foreach (var dep in deps)
            {
                if (!units.Contains(dep))
                {
                    error = Strings.Format("PlanConcurrencyUnknown", dep);
                    return false;
                }

                if (dep == unit)
                {
                    error = Strings.Format("PlanConcurrencySelf", unit);
                    return false;
                }
            }

            dependsOn[unit] = deps.Distinct().Order().ToList();
        }

        if (CycleAt(dependsOn) is { } cycle)
        {
            error = Strings.Format("PlanConcurrencyCycle", cycle);
            return false;
        }

        return true;
    }

    /// <summary>Removes a Markdown code fence around the reply, when there is one.</summary>
    private static string Unfence(string reply)
    {
        var text = reply.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstBreak = text.IndexOf('\n');
        if (firstBreak < 0)
        {
            return string.Empty;
        }

        text = text[(firstBreak + 1)..].TrimEnd();
        if (text.EndsWith("```", StringComparison.Ordinal))
        {
            text = text[..^3];
        }

        return text.Trim();
    }

    /// <summary>The unit number where a dependency cycle is found, or null when the dependencies form no cycle.</summary>
    private static int? CycleAt(IReadOnlyDictionary<int, IReadOnlyList<int>> edges)
    {
        var finished = new Dictionary<int, bool>();
        foreach (var start in edges.Keys.Order())
        {
            if (Visit(start) is { } found)
            {
                return found;
            }
        }

        return null;

        int? Visit(int node)
        {
            if (finished.TryGetValue(node, out var done))
            {
                return done ? null : node;
            }

            finished[node] = false;
            if (edges.TryGetValue(node, out var next))
            {
                foreach (var dep in next.Where(edges.ContainsKey))
                {
                    if (Visit(dep) is { } found)
                    {
                        return found;
                    }
                }
            }

            finished[node] = true;
            return null;
        }
    }
}
