namespace AiDevHelpers.Helpers.FileEditHelper;

using AiDevHelpers.Common;

/// <summary>
/// Applies a .NET edit inside a running IDE and launches the preferred IDE when none is open. Implemented in MCP Core.
/// The planner calls it only at confirm, so a plan never starts an IDE.
/// </summary>
public interface IIdeEditApplier
{
    /// <summary>Starts the preferred IDE for the solution and waits until it answers. Null on success, otherwise the reason.</summary>
    Task<string?> LaunchAsync(string solutionPath, CancellationToken ct);

    /// <summary>Applies one edit inside the IDE for the solution. A file with unsaved IDE changes is refused, never written.</summary>
    Task<EditResult> ApplyAsync(EditOperation op, string root, string solutionPath, CancellationToken ct);

    /// <summary>
    /// Creates a new .NET file through the IDE: a source file written and added to its owning project, or a new solution. The
    /// default refuses, so an applier that predates create keeps compiling and refuses cleanly.
    /// </summary>
    Task<EditResult> CreateAsync(string filePath, string content, string root, string solutionPath, CancellationToken ct) =>
        Task.FromResult(new EditResult(false, Strings.Get("PlanNoIdeCreate"), filePath));
}
