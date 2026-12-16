using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>The IDE seam: .NET files need an IDE route at plan time; other files are not routed. Written before the seam exists.</summary>
public sealed class IdeRoutingTests : IDisposable
{
    private readonly string _root = Path.Combine(@"F:\scratch", "fe-ide-" + Guid.NewGuid().ToString("N"));

    public IdeRoutingTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Program.cs"), "class A { }");
        File.WriteAllText(Path.Combine(_root, "notes.txt"), "hello");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class FakeRouter(IdeRoute route) : IIdeEditRouter
    {
        public IdeRoute Resolve(string root) => route;
    }

    private static ReplaceOperation Replace(string file) => new(file, "class", "record");

    [Fact]
    public async Task A_dotnet_file_with_no_IDE_open_is_refused_at_plan_time()
    {
        var planner = new FileEditPlanner(new FileEditEngine(), router: new FakeRouter(new IdeRoute(IdeRouteStatus.NoInstance, null, "no IDE")));

        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        Assert.Null(plan);
    }

    [Fact]
    public async Task A_dotnet_file_with_several_matching_solutions_is_refused()
    {
        var planner = new FileEditPlanner(new FileEditEngine(), router: new FakeRouter(new IdeRoute(IdeRouteStatus.Ambiguous, null, "two solutions")));

        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        Assert.Null(plan);
    }

    [Fact]
    public async Task A_dotnet_file_with_one_IDE_route_is_planned()
    {
        var planner = new FileEditPlanner(new FileEditEngine(), router: new FakeRouter(new IdeRoute(IdeRouteStatus.Ok, @"F:\x\app.sln", null)));

        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        Assert.NotNull(plan);
    }

    [Fact]
    public async Task A_text_file_is_planned_even_with_no_IDE_open()
    {
        var planner = new FileEditPlanner(new FileEditEngine(), router: new FakeRouter(new IdeRoute(IdeRouteStatus.NoInstance, null, "no IDE")));

        var plan = await planner.PlanAsync(new ReplaceOperation("notes.txt", "hello", "bye"), _root);

        Assert.NotNull(plan);
    }
}
