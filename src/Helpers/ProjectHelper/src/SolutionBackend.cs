using AiDevHelpers.Common.Processes;

namespace AiDevHelpers.Helpers.ProjectHelper;

/// <summary>
/// One solution to create. <paramref name="Folder"/> is repo-relative with forward slashes (empty for the repo root);
/// <paramref name="FolderFull"/> is the same folder as an absolute path.
/// </summary>
public sealed record SolutionCreate(string Root, string Name, string Template, string Format, string Folder, string FolderFull);

public sealed record BackendResult(bool Success, string? Detail);

/// <summary>
/// Makes the solution files. The plan check and the rollback stay in <see cref="SolutionCreator"/>; a backend only creates.
/// Backends: the .NET SDK here, Visual Studio and VS Code in the MCP server.
/// </summary>
public interface ISolutionBackend
{
    /// <summary>Short name the plan reports, for example <c>dotnet</c>.</summary>
    string Name { get; }

    Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct);
}

/// <summary>Creates the solution with <c>dotnet new</c>: the bare <c>sln</c> template with <c>--format</c>, or a listed solution template.</summary>
public sealed class DotnetSolutionBackend(RunCommand run) : ISolutionBackend
{
    public string Name => "dotnet";

    public async Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct)
    {
        var bare = string.Equals(create.Template, "sln", StringComparison.OrdinalIgnoreCase);
        var arguments = bare
            ? new List<string> { "new", "sln", "--format", create.Format.ToLowerInvariant(), "-n", create.Name, "-o", create.FolderFull }
            : ["new", create.Template, "-n", create.Name, "-o", create.FolderFull];
        var result = await run(new CommandRequest
        {
            FileName = "dotnet",
            Arguments = arguments,
            WorkingDirectory = create.Root,
            Timeout = TimeSpan.FromMinutes(5),
        }, ct);
        return new BackendResult(result.Success, result.StdErr.Length > 0 ? result.StdErr : result.StdOut);
    }
}
