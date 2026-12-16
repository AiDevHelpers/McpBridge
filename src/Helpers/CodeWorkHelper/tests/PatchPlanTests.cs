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
