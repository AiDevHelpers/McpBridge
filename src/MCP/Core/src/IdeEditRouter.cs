using AiDevHelpers.Helpers.FileEditHelper;
using AiDevHelpers.IdeHelpers.Core;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Routes a workspace root to the one running IDE instance that has its solution open. Ambiguity and absence are refusals, never a silent choice.
/// </summary>
public sealed class IdeEditRouter(IIdeBridge bridge) : IIdeEditRouter
{
    public IdeRoute Resolve(string root)
    {
        try
        {
            var solutions = Directory.Exists(root)
                ? Directory.EnumerateFiles(root, "*.sln").Concat(Directory.EnumerateFiles(root, "*.slnx")).ToList()
                : [];
            var running = bridge.ListRunning();
            var route = Decide(solutions, running);
            AiDevHelpers.Common.IdeDiagnosticLog.Record("router",
                $"root={root} solutions=[{string.Join(", ", solutions)}] instances=[{string.Join(", ", running.Select(i => $"{i.Pid}:{i.SolutionPath}"))}] status={route.Status} solution={route.SolutionPath}");
            return route;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new IdeRoute(IdeRouteStatus.Error, null, ex.Message);
        }
    }

    /// <summary>The routing rule, pure so it is tested without an IDE: one solution and one instance that has it open.</summary>
    public static IdeRoute Decide(IReadOnlyList<string> solutions, IReadOnlyList<VsInstance> instances)
    {
        if (solutions.Count == 0)
            return new IdeRoute(IdeRouteStatus.NoInstance, null, Strings.Get("IdeRouteNoSolution"));

        if (solutions.Count > 1)
            return new IdeRoute(IdeRouteStatus.Ambiguous, null, Strings.Get("IdeRouteMultipleSolutions"));

        var solution = solutions[0];
        var owners = instances.Where(i => PathCompare.Same(i.SolutionPath, solution)).ToList();
        if (owners.Count == 0)
            return new IdeRoute(IdeRouteStatus.NoInstance, solution, Strings.Get("IdeRouteNoInstance"));

        if (owners.Count > 1)
            return new IdeRoute(IdeRouteStatus.Ambiguous, solution, Strings.Get("IdeRouteAmbiguousInstances"));

        return new IdeRoute(IdeRouteStatus.Ok, solution, null);
    }
}
