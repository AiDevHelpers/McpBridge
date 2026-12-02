using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class PlanExecutorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "planexecutor-" + Guid.NewGuid().ToString("N"));
    private readonly PlanStore _store = new();
    private readonly PlanExecutor _executor;

    public PlanExecutorTests()
    {
        _ = Directory.CreateDirectory(_root);
        PatchEngine patch = new(Options.Create(new CodeWorkOptions()), new NoOpFileReindexer(), NullLogger<PatchEngine>.Instance);
        _executor = new PlanExecutor(patch, _store, NullLogger<PlanExecutor>.Instance);
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private static PlanStep ReplaceStep(int n, string file, string oldText, string newText) => new()
    {
        StepNumber = n,
        Description = $"Step {n}",
        FilePath = file,
        Operation = new ReplaceOperation { FilePath = file, OldText = oldText, NewText = newText }
    };

    private static PlanStep AiStep(int n) => new()
    {
        StepNumber = n,
        Description = $"Step {n}",
        RequiresAIHelp = true
    };

    private CodePlan SavePlan(params PlanStep[] steps)
    {
        CodePlan plan = new() { PlanId = "p1", SessionId = "s1", Steps = steps };
        _store.Save(plan);
        return plan;
    }

    [Fact]
    public async Task MissingStep_ReturnsError()
    {
        CodePlan plan = SavePlan();

        StepExecutionResult result = await _executor.ExecuteStepAsync(plan, 5, _root);

        Assert.NotNull(result.Error);
        Assert.Contains("does not exist", result.Error, StringComparison.Ordinal);
        Assert.Equal("Step not found", result.Step.Description);
    }

    [Fact]
    public async Task AiHelpStep_WithoutContent_ReturnsNeedsAiAndPrompt()
    {
        CodePlan plan = SavePlan(AiStep(1));

        StepExecutionResult result = await _executor.ExecuteStepAsync(plan, 1, _root);

        Assert.True(result.NeedsAI);
        Assert.Contains("requires your input", result.AIPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AiHelpStep_WithResolvedContent_AppliesReplacement()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), "hello world");
        PlanStep step = ReplaceStep(1, "a.txt", "hello", "placeholder") with { RequiresAIHelp = true };
        CodePlan plan = SavePlan(step);

        StepExecutionResult result = await _executor.ExecuteStepAsync(plan, 1, _root, resolvedContent: "goodbye");

        Assert.False(result.NeedsAI);
        Assert.True(result.Patch?.Success);
        Assert.Equal("goodbye world", File.ReadAllText(Path.Combine(_root, "a.txt")));
    }

    [Fact]
    public async Task Apply_UpdatesStatusInStore_ToCompleted()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), "hello world");
        CodePlan plan = SavePlan(ReplaceStep(1, "a.txt", "hello", "goodbye"));

        _ = await _executor.ExecuteStepAsync(plan, 1, _root);

        Assert.Equal(PlanStepStatus.Completed, _store.Get("p1")!.Steps[0].Status);
    }

    [Fact]
    public async Task Apply_UpdatesStatusInStore_ToFailed()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), "hello world");
        CodePlan plan = SavePlan(ReplaceStep(1, "a.txt", "not-present", "x"));

        StepExecutionResult result = await _executor.ExecuteStepAsync(plan, 1, _root);

        Assert.False(result.Patch?.Success);
        Assert.Equal(PlanStepStatus.Failed, _store.Get("p1")!.Steps[0].Status);
    }

    [Fact]
    public async Task ExecutePlan_StopsAtFirstAiHandoffOrFailure()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), "hello world");
        CodePlan plan = SavePlan(
            ReplaceStep(1, "a.txt", "hello", "goodbye"),
            AiStep(2),
            ReplaceStep(3, "a.txt", "world", "earth"));

        List<StepExecutionResult> results = [];
        await foreach (StepExecutionResult r in _executor.ExecutePlanAsync(plan, _root))
        {
            results.Add(r);
        }

        Assert.Equal(2, results.Count);
        Assert.False(results[0].NeedsAI);
        Assert.True(results[1].NeedsAI);
    }

    [Fact]
    public async Task ExecutePlan_Cancelled_Throws()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        CodePlan plan = SavePlan(AiStep(1));

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await foreach (StepExecutionResult _ in _executor.ExecutePlanAsync(plan, _root, cts.Token))
            {
            }
        });
    }
}
