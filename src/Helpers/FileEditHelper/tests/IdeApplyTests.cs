using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>Confirm routes .NET edits to the IDE applier: launches the IDE only at confirm, never writes the disk itself.</summary>
public sealed class IdeApplyTests : IDisposable
{
    private readonly string _root = Path.Combine(@"F:\scratch", "fe-apply-" + Guid.NewGuid().ToString("N"));
    private const string Sln = @"F:\x\app.sln";

    public IdeApplyTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Program.cs"), "class A { }");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    /// <summary>Answers Ok once the applier has launched the IDE, as the real registry does after a launch.</summary>
    private sealed class ScriptedRouter(IdeRoute before, IdeRoute after) : IIdeEditRouter
    {
        public bool Launched { get; set; }

        public IdeRoute Resolve(string root) => Launched ? after : before;
    }

    private sealed class FakeApplier(ScriptedRouter? router, string? launchError = null, EditResult? applyResult = null, string? writeOnApply = null) : IIdeEditApplier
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

        public Task<EditResult> ApplyAsync(EditOperation op, string root, string solutionPath, CancellationToken ct)
        {
            Calls.Add("apply:" + solutionPath);
            if (writeOnApply is not null)
            {
                File.WriteAllText(Path.Combine(root, op.FilePath), writeOnApply);
            }

            return Task.FromResult(applyResult ?? new EditResult(true, null, op.FilePath, 1));
        }
    }

    private static ReplaceOperation Replace(string file) => new(file, "class", "record");

    private FileEditPlanner Planner(ScriptedRouter router, IIdeEditApplier applier) =>
        new(new FileEditEngine(), router: router, applier: applier);

    [Fact]
    public async Task Open_IDE_applies_through_the_applier_and_leaves_the_disk_to_it()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeApplier(router);
        var planner = Planner(router, applier);
        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        var result = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["apply:" + Sln], applier.Calls);
        Assert.Equal("class A { }", File.ReadAllText(Path.Combine(_root, "Program.cs")));
    }

    [Fact]
    public async Task Closed_IDE_is_launched_only_at_confirm_then_applied()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.NoInstance, Sln, "none"), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeApplier(router);
        var planner = Planner(router, applier);

        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);
        Assert.NotNull(plan);
        Assert.Empty(applier.Calls);

        var result = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["launch:" + Sln, "apply:" + Sln], applier.Calls);
    }

    [Fact]
    public async Task Failed_launch_refuses_confirm_and_applies_nothing()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.NoInstance, Sln, "none"), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeApplier(router, launchError: "the IDE did not start");
        var planner = Planner(router, applier);
        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        var result = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(result.Ok);
        Assert.Equal(["launch:" + Sln], applier.Calls);
        Assert.Equal("class A { }", File.ReadAllText(Path.Combine(_root, "Program.cs")));
    }

    [Fact]
    public async Task Dirty_buffer_refusal_from_the_IDE_is_returned_and_the_disk_is_untouched()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeApplier(router, applyResult: new EditResult(false, "unsaved changes in the IDE", "Program.cs"));
        var planner = Planner(router, applier);
        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        var result = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(result.Ok);
        Assert.Equal("class A { }", File.ReadAllText(Path.Combine(_root, "Program.cs")));
    }

    [Fact]
    public async Task Rename_on_a_dotnet_file_is_refused_at_confirm_not_written()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeApplier(router);
        var planner = Planner(router, applier);
        var plan = await planner.PlanAsync(new RenameOperation("Program.cs", "class", "record"), _root);
        Assert.NotNull(plan);

        var result = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(result.Ok);
        Assert.Empty(applier.Calls);
        Assert.Equal("class A { }", File.ReadAllText(Path.Combine(_root, "Program.cs")));
    }

    [Fact]
    public async Task Failed_IDE_reply_after_the_file_changed_on_disk_reports_an_unknown_outcome()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeApplier(router, applyResult: new EditResult(false, "The IDE gave no usable reply to the edit.", "Program.cs"), writeOnApply: "class B { }");
        var planner = Planner(router, applier);
        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        var result = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(result.Ok);
        Assert.Contains("unknown", result.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no usable reply", result.Error ?? string.Empty);
    }

    [Fact]
    public async Task Failed_IDE_reply_with_the_file_unchanged_keeps_the_IDE_error()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.Ok, Sln, null), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var applier = new FakeApplier(router, applyResult: new EditResult(false, "The IDE gave no usable reply to the edit.", "Program.cs"));
        var planner = Planner(router, applier);
        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        var result = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(result.Ok);
        Assert.Equal("The IDE gave no usable reply to the edit.", result.Error);
    }

    [Fact]
    public async Task Plan_reports_the_IDE_state_in_its_summary()
    {
        var router = new ScriptedRouter(new IdeRoute(IdeRouteStatus.NoInstance, Sln, "none"), new IdeRoute(IdeRouteStatus.Ok, Sln, null));
        var planner = Planner(router, new FakeApplier(router));

        var plan = await planner.PlanAsync(Replace("Program.cs"), _root);

        Assert.NotNull(plan);
        Assert.Contains(Sln, plan!.Summary);
    }
}
