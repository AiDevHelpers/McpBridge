using AiDevHelpers.Helpers.FileEditHelper;
using AiDevHelpers.IdeHelpers.Core;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Picks the IDE instance that edits a solution, from an explicit ide or pid, the preferred IDE, and the instances running.
/// Pure: no launch, no pipe. A Refused route never launches; a LaunchRequired route names the IDE to start.
/// </summary>
public static class IdePrecedence
{
    private const string VisualStudio = "VisualStudio";
    private const string VsCode = "VsCode";

    public static IdeRoute Decide(string solution, string? ide, int? pid, string? preferred, IReadOnlyList<VsInstance> running)
    {
        // (1) An explicit pid names one window; it must agree with ide and hold the solution.
        if (pid is int wanted)
        {
            var window = running.FirstOrDefault(i => i.Pid == wanted);
            if (window is null)
            {
                return Refuse(solution, Strings.Format("IdePrecedencePidNotFound", wanted));
            }

            if (!string.IsNullOrWhiteSpace(ide) && !string.Equals(ide, window.Ide, StringComparison.OrdinalIgnoreCase))
            {
                return Refuse(solution, Strings.Get("IdePrecedencePidMismatch"));
            }

            if (!SolutionMatch.Matches(window.SolutionPath, solution))
            {
                return Refuse(solution, Strings.Get("IdePrecedencePidWithoutSolution"));
            }

            return new IdeRoute(IdeRouteStatus.Ok, solution, null, window.Ide, window.Pid);
        }

        var holding = running.Where(i => SolutionMatch.Matches(i.SolutionPath, solution)).ToList();

        // (2) An explicit ide uses only that IDE's instances.
        if (!string.IsNullOrWhiteSpace(ide))
        {
            var ofIde = running.Where(i => string.Equals(i.Ide, ide, StringComparison.OrdinalIgnoreCase)).ToList();
            var mine = holding.Where(i => string.Equals(i.Ide, ide, StringComparison.OrdinalIgnoreCase)).ToList();
            if (ofIde.Count == 0)
            {
                return Refuse(solution, Strings.Format("IdePrecedenceIdeNotRunning", ide));
            }

            if (mine.Count == 0)
            {
                return Refuse(solution, Strings.Format("IdePrecedenceIdeWithoutSolution", ide));
            }

            if (mine.Count > 1)
            {
                return Refuse(solution, Strings.Format("IdePrecedenceIdeAmbiguous", ide));
            }

            return Ok(solution, mine[0]);
        }

        // (3) A preference decides which IDE edits; the other IDE never takes over.
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            if (!string.Equals(preferred, VisualStudio, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(preferred, VsCode, StringComparison.OrdinalIgnoreCase))
            {
                return Refuse(solution, Strings.Format("IdePrecedenceInvalidPreference", preferred));
            }

            var mine = holding.Where(i => string.Equals(i.Ide, preferred, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count > 1)
            {
                return Refuse(solution, Strings.Format("IdePrecedencePreferredAmbiguous", preferred));
            }

            if (mine.Count == 1)
            {
                return Ok(solution, mine[0]);
            }

            var openWithout = running.Any(i => string.Equals(i.Ide, preferred, StringComparison.OrdinalIgnoreCase));
            if (openWithout)
            {
                return Refuse(solution, Strings.Format("IdePrecedencePreferredWithoutSolution", preferred));
            }

            return new IdeRoute(IdeRouteStatus.LaunchRequired, solution, null, preferred, null);
        }

        // (4) No preference: the one IDE that holds the solution, or a refusal.
        if (holding.Count == 1)
        {
            return Ok(solution, holding[0]);
        }

        if (holding.Count > 1)
        {
            return Refuse(solution, Strings.Get("IdePrecedenceAmbiguousOpen"));
        }

        if (running.Count > 0)
        {
            return Refuse(solution, Strings.Get("IdePrecedenceOpenWithoutSolution"));
        }

        return Refuse(solution, Strings.Get("IdePrecedenceNothingOpen"));
    }

    private static IdeRoute Ok(string solution, VsInstance instance) =>
        new(IdeRouteStatus.Ok, solution, null, instance.Ide, instance.Pid);

    private static IdeRoute Refuse(string solution, string reason) =>
        new(IdeRouteStatus.Refused, solution, reason);
}
