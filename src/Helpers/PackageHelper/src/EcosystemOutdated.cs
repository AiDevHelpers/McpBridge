using System.Text.Json;
using AiDevHelpers.Common.Processes;

namespace AiDevHelpers.Helpers.PackageHelper;

/// <summary>Runs a package tool (npm, pip). Injected so tests can supply the output.</summary>
public interface ICommandRunner
{
    Task<(int ExitCode, string Output)> RunAsync(string fileName, string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default);
}

/// <summary>Runs the tool through the shared Common runner and returns stdout and stderr together.</summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    public async Task<(int ExitCode, string Output)> RunAsync(string fileName, string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
    {
        var result = await CommandRunner.RunAsync(new CommandRequest { FileName = fileName, Arguments = arguments, WorkingDirectory = workingDirectory }, ct);
        if (!result.Launched)
        {
            throw new InvalidOperationException(Strings.Format("PackageToolNotFound", fileName));
        }

        return (result.ExitCode, result.StdOut + result.StdErr);
    }
}

/// <summary>An outdated npm or pip package. Current and Latest are the installed and newest versions.</summary>
public sealed record EcosystemUpdate(string Ecosystem, string Folder, string Package, string Current, string Latest);

/// <summary>Outdated npm packages in a folder with package.json, from <c>npm outdated --json</c>. npm exits 1 when anything is outdated, so the output decides.</summary>
public static class NpmOutdated
{
    public static async Task<IReadOnlyList<EcosystemUpdate>> PlanAsync(ICommandRunner runner, string folder, CancellationToken ct = default)
    {
        var (exit, output) = await runner.RunAsync("npm", folder, ["outdated", "--json"], ct);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(output.Trim().Length == 0 ? "{}" : output);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(Strings.Format("NpmOutdatedFailed", exit, folder, output.Trim()));
        }

        using (doc)
        {
            return doc.RootElement.EnumerateObject()
                .Select(p => new EcosystemUpdate("npm", folder, p.Name,
                    p.Value.TryGetProperty("current", out var c) ? c.GetString() ?? string.Empty : string.Empty,
                    p.Value.TryGetProperty("latest", out var l) ? l.GetString() ?? string.Empty : string.Empty))
                .ToList();
        }
    }
}

/// <summary>Outdated pip packages from <c>pip list --outdated --format json</c>, run in the folder that holds the requirements file.</summary>
public static class PipOutdated
{
    public static async Task<IReadOnlyList<EcosystemUpdate>> PlanAsync(ICommandRunner runner, string folder, CancellationToken ct = default)
    {
        var (exit, output) = await runner.RunAsync("pip", folder, ["list", "--outdated", "--format", "json"], ct);
        if (exit != 0)
        {
            throw new InvalidOperationException(Strings.Format("PipOutdatedFailed", exit, folder, output.Trim()));
        }

        using var doc = JsonDocument.Parse(output.Trim().Length == 0 ? "[]" : output);
        return doc.RootElement.EnumerateArray()
            .Select(p => new EcosystemUpdate("pip", folder, p.GetProperty("name").GetString() ?? string.Empty,
                p.GetProperty("version").GetString() ?? string.Empty,
                p.GetProperty("latest_version").GetString() ?? string.Empty))
            .ToList();
    }
}
