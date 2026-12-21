using AiDevHelpers.Helpers.FileEditHelper;
using AiDevHelpers.IdeHelpers.Core;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class IdeEditRouterTests
{
    private const string Sln = @"F:\source\app\app.sln";

    private static VsInstance Instance(int pid, string solution) =>
        new(pid, "pipe" + pid, solution, DateTime.UtcNow, "VisualStudio", Array.Empty<string>());

    [Fact]
    public void One_solution_with_one_open_instance_routes_to_it()
    {
        var r = IdeEditRouter.Decide([Sln], [Instance(10, Sln)]);

        Assert.Equal(IdeRouteStatus.Ok, r.Status);
        Assert.Equal(Sln, r.SolutionPath);
    }

    [Fact]
    public void No_solution_file_is_no_instance()
    {
        var r = IdeEditRouter.Decide([], [Instance(10, Sln)]);

        Assert.Equal(IdeRouteStatus.NoInstance, r.Status);
    }

    [Fact]
    public void A_solution_with_no_open_instance_is_no_instance()
    {
        var r = IdeEditRouter.Decide([Sln], [Instance(10, @"F:\other\other.sln")]);

        Assert.Equal(IdeRouteStatus.NoInstance, r.Status);
    }

    [Fact]
    public void Two_solution_files_are_ambiguous()
    {
        var r = IdeEditRouter.Decide([Sln, @"F:\source\app\other.sln"], [Instance(10, Sln)]);

        Assert.Equal(IdeRouteStatus.Ambiguous, r.Status);
    }

    [Fact]
    public void Two_instances_with_the_same_solution_are_ambiguous()
    {
        var r = IdeEditRouter.Decide([Sln], [Instance(10, Sln), Instance(11, Sln)]);

        Assert.Equal(IdeRouteStatus.Ambiguous, r.Status);
    }
}
