using FE = AiDevHelpers.Helpers.FileEditHelper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class PatchPlanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "patchplan-" + Guid.NewGuid().ToString("N"));
    private readonly PatchEngine _engine;

    public PatchPlanTests()
    {
        _ = Directory.CreateDirectory(_root);
        _engine = new PatchEngine(Options.Create(new CodeWorkOptions()), new NoOpFileReindexer(), NullLogger<PatchEngine>.Instance);
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private static ReplaceOperation Replace(string file, string oldText, string newText) =>
        new() { FilePath = file, OldText = oldText, NewText = newText };

    /// <summary>A .NET plan-and-confirm through PatchEngine goes to the IDE applier, not the disk.</summary>
    [Fact]
    public async Task A_dotnet_patch_is_applied_through_the_ide_applier()
    {
        var dir = Path.Combine(@"F:\scratch", "patch-ide-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "Program.cs");
        File.WriteAllText(file, "class A { }");
        var applier = new IdeSpy();
        var router = new OkRouter(@"F:\x\app.sln");
        try
        {
            var engine = new PatchEngine(Options.Create(new CodeWorkOptions()), new NoOpFileReindexer(),
                NullLogger<PatchEngine>.Instance, router, applier);

            var result = await engine.PlanAndConfirmAsync(
                new ReplaceOperation { FilePath = "Program.cs", OldText = "class", NewText = "record" }, dir);

            Assert.Equal(["apply:" + @"F:\x\app.sln"], applier.Calls);
            Assert.Equal("class A { }", File.ReadAllText(file));
            Assert.True(result.Success, result.Error);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class OkRouter(string sln) : FE.IIdeEditRouter
    {
        public FE.IdeRoute Resolve(string root) => new(FE.IdeRouteStatus.Ok, sln, null);
    }

    private sealed class IdeSpy : FE.IIdeEditApplier
    {
        public List<string> Calls { get; } = [];

        public Task<string?> LaunchAsync(string solutionPath, CancellationToken ct) => Task.FromResult<string?>(null);

        public Task<FE.EditResult> ApplyAsync(FE.EditOperation op, string root, string solutionPath, CancellationToken ct)
        {
            Calls.Add("apply:" + solutionPath);
            return Task.FromResult(new FE.EditResult(true, null, op.FilePath, 1));
        }
    }

    [Fact]
    public async Task Plan_WritesNothing_AndConfirmApplies()
    {
        string path = Path.Combine(_root, "p.txt");
        File.WriteAllText(path, "alpha beta");

        PatchPlanResult plan = await _engine.PlanAsync(Replace("p.txt", "alpha", "ALPHA"), _root);

        Assert.NotNull(plan.Token);
        Assert.Equal("alpha beta", File.ReadAllText(path));

        PatchResult result = await _engine.ConfirmAsync(plan.Token!, _root);

        Assert.True(result.Success, result.Error);
        Assert.Equal("ALPHA beta", File.ReadAllText(path));
    }

    [Fact]
    public async Task Plan_FailingEdit_GivesNoToken()
    {
        File.WriteAllText(Path.Combine(_root, "f.txt"), "alpha");

        PatchPlanResult plan = await _engine.PlanAsync(Replace("f.txt", "missing", "x"), _root);

        Assert.Null(plan.Token);
        Assert.False(string.IsNullOrEmpty(plan.Error));
    }

    [Fact]
    public async Task Confirm_TokenIsSingleUse()
    {
        File.WriteAllText(Path.Combine(_root, "s.txt"), "one two");
        PatchPlanResult plan = await _engine.PlanAsync(Replace("s.txt", "one", "1"), _root);

        Assert.True((await _engine.ConfirmAsync(plan.Token!, _root)).Success);
        PatchResult again = await _engine.ConfirmAsync(plan.Token!, _root);

        Assert.False(again.Success);
    }

    [Fact]
    public async Task Confirm_RefusesWhenFileChangedAfterPlan()
    {
        string path = Path.Combine(_root, "c.txt");
        File.WriteAllText(path, "alpha beta");
        PatchPlanResult plan = await _engine.PlanAsync(Replace("c.txt", "alpha", "ALPHA"), _root);

        File.WriteAllText(path, "alpha gamma");
        PatchResult result = await _engine.ConfirmAsync(plan.Token!, _root);

        Assert.False(result.Success);
        Assert.Equal("alpha gamma", File.ReadAllText(path));
    }

    [Fact]
    public async Task Confirm_UnknownToken_IsRefused()
    {
        PatchResult result = await _engine.ConfirmAsync("00112233445566778899AABBCCDDEEFF", _root);

        Assert.False(result.Success);
    }
}
