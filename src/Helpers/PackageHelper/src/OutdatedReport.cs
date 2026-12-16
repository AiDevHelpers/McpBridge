using System.Text.Json;

namespace AiDevHelpers.Helpers.PackageHelper;

/// <summary>Outdated packages for every ecosystem in a repo. A failing tool is listed in Errors, never dropped silently.</summary>
public sealed record OutdatedReport(IReadOnlyList<PackageUpdate> Nuget, IReadOnlyList<EcosystemUpdate> Npm, IReadOnlyList<EcosystemUpdate> Pip, IReadOnlyList<string> Errors, IReadOnlyList<string> Vulnerable);

/// <summary>Runs the NuGet, npm and pip planners over a repo root. Used when the package checks find issues.</summary>
public static class OutdatedReportBuilder
{
    public static async Task<OutdatedReport> BuildAsync(string root, IPackageRunner dotnet, ICommandRunner commands, IPackageSupport support, CancellationToken ct = default)
    {
        var nuget = new List<PackageUpdate>();
        var npm = new List<EcosystemUpdate>();
        var pip = new List<EcosystemUpdate>();
        var vulnerable = new List<string>();
        var errors = new List<string>();
        var planner = new OutdatedPlanner(dotnet, support);

        foreach (var solution in Directory.EnumerateFiles(root, "*.slnx").Concat(Directory.EnumerateFiles(root, "*.sln")))
        {
            var target = Path.GetFileName(solution);
            try
            {
                nuget.AddRange(await planner.PlanAsync(root, target, ct));
                vulnerable.AddRange(await planner.VulnerableAsync(root, target, ct));
            }
            catch (InvalidOperationException)
            {
                // dotnet list fails for the whole solution when one project is not a PackageReference project (an .esproj).
                // Check each project on its own so the rest still get checked; a project that still fails is reported in Errors.
                foreach (var project in PackageChecks.Enumerate(root, "*.csproj"))
                {
                    var relative = Path.GetRelativePath(root, project);
                    await Guard(errors, async () => nuget.AddRange(await planner.PlanAsync(root, relative, ct)));
                    await Guard(errors, async () => vulnerable.AddRange(await planner.VulnerableAsync(root, relative, ct)));
                }
            }
        }

        foreach (var package in PackageChecks.Enumerate(root, "package.json"))
        {
            var folder = Path.GetDirectoryName(package)!;
            await Guard(errors, async () => npm.AddRange(await NpmOutdated.PlanAsync(commands, folder, ct)));
        }

        foreach (var requirements in PackageChecks.Enumerate(root, "requirements.txt"))
        {
            var folder = Path.GetDirectoryName(requirements)!;
            await Guard(errors, async () => pip.AddRange(await PipOutdated.PlanAsync(commands, folder, ct)));
        }

        return new OutdatedReport(nuget, npm, pip, errors, vulnerable);
    }

    private static async Task Guard(List<string> errors, Func<Task> plan)
    {
        try
        {
            await plan();
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            errors.Add(ex.Message);
        }
    }
}
