using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>Create makes new files only: .NET files go to the IDE applier, text files are written directly, and nothing is overwritten.</summary>
public sealed class CreateTests : IDisposable
{
    private readonly string _root = Path.Combine(Directory.Exists(@"F:\") ? @"F:\scratch" : Path.GetTempPath(), "fe-create-" + Guid.NewGuid().ToString("N"));
    private const string Sln = @"F:\x\app.sln";

    public CreateTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class ScriptedRouter(IdeRoute before, IdeRoute after) : IIdeEditRouter
    {
        public bool Launched { get; set; }

        public IdeRoute Resolve(string root) => Launched ? after : before;
    }

    /// <summary>Records the calls and, like the real applier, leaves the disk to the IDE: it writes nothing itself.</summary>
    private sealed class FakeCreateApplier(ScriptedRouter? router, string? launchError = null, EditResult? createResult = null) : IIdeEditApplier
    {
        public List<string> Calls { get; } = [];

        public Task<string?> LaunchAsync(string solutionPath, CancellationToken ct)
        {
            Calls.Add("launch:" + solutionPath);
            if (launchError is null && router is not null)
            {
                router.Launched = true;
            }

            return Task.FromResult(launchError);
        }

        public Task<EditResult> ApplyAsync(EditOperation op, string root, string solutionPath, CancellationToken ct) =>
            throw new InvalidOperationException("create must not call apply");

        public Task<EditResult> CreateAsync(string filePath, string content, string root, string solutionPath, CancellationToken ct)
        {
            Calls.Add("create:" + filePath + ":" + solutionPath);
            return Task.FromResult(createResult ?? new EditResult(true, null, filePath));
        }
    }

    private FileEditPlanner Planner(IIdeEditRouter? router, IIdeEditApplier? applier) =>
        new(new FileEditEngine(), router: router, applier: applier);

    [Fact]
    public async Task New_source_file_goes_to_the_IDE_applier_and_is_not_written_here()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeCreateApplier(router);

        var result = await Planner(router, applier).CreateAsync("Models/Foo.cs", "class Foo { }", _root, dryRun: false);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["create:Models/Foo.cs:" + Sln], applier.Calls);
        Assert.False(File.Exists(Path.Combine(_root, "Models", "Foo.cs")));
    }

    [Fact]
    public async Task Existing_file_is_refused_and_the_IDE_is_not_called()
    {
        File.WriteAllText(Path.Combine(_root, "Program.cs"), "class A { }");
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeCreateApplier(router);

        var result = await Planner(router, applier).CreateAsync("Program.cs", "class B { }", _root, dryRun: false);

        Assert.False(result.Ok);
        Assert.Empty(applier.Calls);
        Assert.Equal("class A { }", File.ReadAllText(Path.Combine(_root, "Program.cs")));
    }

    [Fact]
    public async Task Dry_run_of_a_source_file_calls_nothing_and_writes_nothing()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeCreateApplier(router);

        var result = await Planner(router, applier).CreateAsync("Foo.cs", "class Foo { }", _root, dryRun: true);

        Assert.True(result.Ok, result.Error);
        Assert.True(result.DryRun);
        Assert.Empty(applier.Calls);
        Assert.False(File.Exists(Path.Combine(_root, "Foo.cs")));
    }

    [Fact]
    public async Task Closed_IDE_is_launched_only_at_confirm_then_the_file_is_created()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.NoInstance, Sln, "none"), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeCreateApplier(router);

        var result = await Planner(router, applier).CreateAsync("Foo.cs", "class Foo { }", _root, dryRun: false);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["launch:" + Sln, "create:Foo.cs:" + Sln], applier.Calls);
    }

    [Fact]
    public async Task Source_file_with_no_solution_is_refused()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.NoInstance, null, null), new IdeRoute(IdeRouteStatus.NoInstance, null, null));
        var applier = new FakeCreateApplier(router);

        var result = await Planner(router, applier).CreateAsync("Foo.cs", "class Foo { }", _root, dryRun: false);

        Assert.False(result.Ok);
        Assert.Empty(applier.Calls);
        Assert.False(File.Exists(Path.Combine(_root, "Foo.cs")));
    }

    [Fact]
    public async Task Text_file_is_written_directly_without_an_IDE()
    {
        var result = await Planner(null, null).CreateAsync("notes/todo.txt", "one\ntwo", _root, dryRun: false);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("one\ntwo", File.ReadAllText(Path.Combine(_root, "notes", "todo.txt")));
    }

    [Fact]
    public async Task Path_outside_the_root_is_refused()
    {
        var result = await Planner(null, null).CreateAsync(@"..\escape.txt", "x", _root, dryRun: false);

        Assert.False(result.Ok);
    }
}
