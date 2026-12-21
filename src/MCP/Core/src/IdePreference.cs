using AiDevHelpers.IdeHelpers.Core;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// The preferred IDE (preferredIde in .claude/aidevhelpers.json) only breaks a tie between IDEs. An explicit ide or instancePid decides
/// first, and a solutionPath leaves the tie to the router, which reads the preference for that solution itself.
/// </summary>
public static class IdePreference
{
    private static readonly string[] KnownIdes = ["VisualStudio", "VsCode"];

    /// <summary>
    /// The ide to send to the router: the caller's own, or the preferred one when both IDEs are running and none was named,
    /// or null to leave the router's default.
    /// </summary>
    public static string? Resolve(string? ide, int? instancePid, string? solutionPath, IReadOnlyList<VsInstance> running, string? preferred)
    {
        if (!string.IsNullOrWhiteSpace(ide))
        {
            return ide;
        }

        if (instancePid is not null || !string.IsNullOrWhiteSpace(solutionPath))
        {
            return null;
        }

        string? canonical = KnownIdes.FirstOrDefault(k => string.Equals(k, preferred?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (canonical is null)
        {
            return null;
        }

        List<string> runningIdes = running.Select(i => i.Ide).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return runningIdes.Count > 1 && runningIdes.Contains(canonical, StringComparer.OrdinalIgnoreCase) ? canonical : null;
    }
}
