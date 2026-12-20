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
        var dir = Path.Combine(Directory.Exists(@"F:\") ? @"F:\scratch" : Path.GetTempPath(), "patch-ide-" + Guid.NewGuid().ToString("N"));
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
    public async Task PlanAndConfirm_applies_in_one_call()
    {
        string path = Path.Combine(_root, "p.txt");
        File.WriteAllText(path, "alpha beta");

        PatchResult result = await _engine.PlanAndConfirmAsync(Replace("p.txt", "alpha", "ALPHA"), _root);

        Assert.True(result.Success, result.Error);
        Assert.Equal("ALPHA beta", File.ReadAllText(path));
    }

    [Fact]
    public async Task PlanAndConfirm_failing_edit_writes_nothing()
    {
        string path = Path.Combine(_root, "f.txt");
        File.WriteAllText(path, "alpha");

        PatchResult result = await _engine.PlanAndConfirmAsync(Replace("f.txt", "missing", "x"), _root);

        Assert.False(result.Success);
        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.Equal("alpha", File.ReadAllText(path));
    }
}
