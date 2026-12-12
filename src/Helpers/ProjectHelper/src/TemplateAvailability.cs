namespace AiDevHelpers.Helpers.ProjectHelper;

/// <summary>
/// One template for project_types_list. <see cref="Info"/> is null for a template the SDK does not list (a workload-provided one).
/// <see cref="Available"/> is null when the installed workloads could not be read.
/// </summary>
public sealed record TemplateAvailabilityEntry(
    string ShortName,
    TemplateInfo? Info,
    TemplateSourceKind Source,
    bool? Available,
    IReadOnlyList<string> RequiredWorkloads,
    IReadOnlyList<string> MissingWorkloads);

/// <summary>
/// Joins the SDK's template list with the workload table and the installed workloads. A listed template is installed; a workload
/// template the SDK does not list is reported too, so a missing workload is visible instead of the template being absent.
/// </summary>
public static class TemplateAvailability
{
    /// <param name="listed">Templates from <c>dotnet new list</c>.</param>
    /// <param name="installed">Installed workload ids, or null when they could not be read.</param>
    public static IReadOnlyList<TemplateAvailabilityEntry> Evaluate(IReadOnlyList<TemplateInfo> listed, IReadOnlyCollection<string>? installed)
    {
        var entries = new List<TemplateAvailabilityEntry>();
        foreach (var template in listed)
        {
            entries.Add(Entry(template.ShortName, template, TemplateSourceKind.Installed, installed));
        }

        foreach (var name in WorkloadCheck.KnownTemplates)
        {
            if (!listed.Any(t => string.Equals(t.ShortName, name, StringComparison.OrdinalIgnoreCase)))
            {
                entries.Add(Entry(name, null, TemplateSourceKind.WorkloadProvided, installed));
            }
        }

        return entries;
    }

    private static TemplateAvailabilityEntry Entry(string shortName, TemplateInfo? info, TemplateSourceKind source, IReadOnlyCollection<string>? installed)
    {
        var required = WorkloadCheck.ForProjectType(shortName);
        if (installed is null)
        {
            return new TemplateAvailabilityEntry(shortName, info, source, null, required, []);
        }

        var missing = WorkloadCheck.Missing(required, installed);
        return new TemplateAvailabilityEntry(shortName, info, source, missing.Count == 0, required, missing);
    }
}
