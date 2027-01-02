namespace AiDevHelpers.Helpers.FileEditHelper;

/// <summary>What the IDE router found for a workspace root.</summary>
public enum IdeRouteStatus
{
    /// <summary>Exactly one open IDE instance owns the root's solution.</summary>
    Ok,

    /// <summary>No IDE instance has the solution open.</summary>
    NoInstance,

    /// <summary>More than one solution or instance matches, so the choice is not made silently.</summary>
    Ambiguous,

    /// <summary>The router could not answer.</summary>
    Error,

    /// <summary>The preference says which IDE to launch on the solution; nothing has launched yet.</summary>
    LaunchRequired,

    /// <summary>The precedence rules refuse the edit. Error says why; no IDE is launched.</summary>
    Refused,
}

/// <summary>The route for one root. SolutionPath is set only when Status is Ok or LaunchRequired; Ide and Pid name the chosen IDE and instance.</summary>
public sealed record IdeRoute(IdeRouteStatus Status, string? SolutionPath, string? Error, string? Ide = null, int? Pid = null);

/// <summary>
/// Resolves which IDE instance edits a workspace root. The MCP host implements it over the IDE bridge; FileEditHelper itself has no IDE reference.
/// </summary>
public interface IIdeEditRouter
{
    IdeRoute Resolve(string root);
}
