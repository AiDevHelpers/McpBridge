namespace AiDevHelpers.Helpers.ProjectHelper;

/// <summary>Where a template comes from: listed by the SDK now, provided by a workload that may not be installed, or unknown.</summary>
public enum TemplateSourceKind
{
    Installed,
    WorkloadProvided,
    Unknown,
}

/// <summary><see cref="Workloads"/> is set only for <see cref="TemplateSourceKind.WorkloadProvided"/>: the workloads that would provide the template.</summary>
public sealed record TemplateSourceResult(TemplateSourceKind Kind, IReadOnlyList<string> Workloads);

/// <summary>
/// Resolves a template short name against the SDK's list. A listed template is installed. An unlisted one that a known workload
/// provides is WorkloadProvided, whether or not that workload is installed (checking that is the workload step's job). Anything
/// else is Unknown.
/// </summary>
public static class TemplateSource
{
    public static TemplateSourceResult Resolve(string shortName, IReadOnlyList<TemplateInfo> listed)
    {
        if (listed.Any(t => string.Equals(t.ShortName, shortName, StringComparison.OrdinalIgnoreCase)))
        {
            return new TemplateSourceResult(TemplateSourceKind.Installed, []);
        }

        var workloads = WorkloadCheck.ForProjectType(shortName);
        return workloads.Count > 0
            ? new TemplateSourceResult(TemplateSourceKind.WorkloadProvided, workloads)
            : new TemplateSourceResult(TemplateSourceKind.Unknown, []);
    }
}
