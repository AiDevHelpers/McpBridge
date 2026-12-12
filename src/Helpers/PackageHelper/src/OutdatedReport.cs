using System.Text.Json;

namespace AiDevHelpers.Helpers.PackageHelper;

/// <summary>Outdated packages for every ecosystem in a repo. A failing tool is listed in Errors, never dropped silently.</summary>
public sealed record OutdatedReport(IReadOnlyList<PackageUpdate> Nuget, IReadOnlyList<EcosystemUpdate> Npm, IReadOnlyList<EcosystemUpdate> Pip, IReadOnlyList<string> Errors);

/// <summary>Runs the NuGet, npm and pip planners over a repo root. Used when the package checks find issues.</summary>
public static class OutdatedReportBuilder
{
    public static async Task<OutdatedReport> BuildAsync(string root, IPackageRunner dotnet, ICommandRunner commands, IPackageSupport support, CancellationToken ct = default)
    {
        var nuget = new List<PackageUpdate>();
        var npm = new List<EcosystemUpdate>();
        var pip = new List<EcosystemUpdate>();
        var errors = new List<string>();
        var planner = new OutdatedPlanner(dotnet, support);

        foreach (var solution in Directory.EnumerateFiles(root, "*.slnx").Concat(Directory.EnumerateFiles(root, "*.sln")))
        {
            await Guard(errors, async () => nuget.AddRange(await planner.PlanAsync(root, Path.GetFileName(solution), ct)));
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

        return new OutdatedReport(nuget, npm, pip, errors);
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
