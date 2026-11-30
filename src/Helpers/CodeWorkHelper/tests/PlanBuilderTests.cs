using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using System.Net.Http;

using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class PlanBuilderTests : IDisposable
{
    // Tier-1 scores 1.0 for this prompt (rename + relocate), so the classifier never calls the model.
    private const string RenamePrompt = "rename and relocate the class";

    private const string OneStepJson =
        """[{"description":"Rename the class","filePath":"Widget.cs","operationType":"replace","oldText":"Widget","newText":"Gadget","confidence":0.9}]""";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "planbuilder-" + Guid.NewGuid().ToString("N"));

    public PlanBuilderTests()
    {
        _ = Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private static PlanBuilder Create(FakeCodeWorkModel model, CodeWorkOptions? options = null)
    {
        IOptions<CodeWorkOptions> config = Options.Create(options ?? new CodeWorkOptions());
        TaskClassifier classifier = new(model, config, NullLogger<TaskClassifier>.Instance);
        ResearchContextService research = new(model, NullLogger<ResearchContextService>.Instance);
        return new PlanBuilder(model, new EmptySymbolLookup(), classifier, research, config, NullLogger<PlanBuilder>.Instance);
    }

    [Fact]
    public async Task ValidJson_BuildsSteps_AndCallsPlannerRole()
    {
        FakeCodeWorkModel model = new(OneStepJson);
        PlanBuilder builder = Create(model);

        CodePlan plan = await builder.BuildPlanAsync(RenamePrompt, "s1", _root);

        Assert.Single(plan.Steps);
        Assert.Equal("Rename the class", plan.Steps[0].Description);
        Assert.Equal(PlanTaskKind.Rename, plan.TaskKind);
        Assert.Single(model.Calls);
        Assert.Equal(CodeWorkModelRole.Planner, model.Calls[0].Role);
    }

    [Fact]
    public async Task FencedJson_IsUnwrapped()
    {
        FakeCodeWorkModel model = new("```json\n" + OneStepJson + "\n```");
        PlanBuilder builder = Create(model);

        CodePlan plan = await builder.BuildPlanAsync(RenamePrompt, "s1", _root);

        Assert.Single(plan.Steps);
        Assert.Equal("Rename the class", plan.Steps[0].Description);
    }

    [Fact]
    public async Task MaxPlanSteps_CapsTheSteps()
    {
        const string twoSteps =
            """[{"description":"a","operationType":"replace"},{"description":"b","operationType":"replace"}]""";
        FakeCodeWorkModel model = new(twoSteps);
        PlanBuilder builder = Create(model, new CodeWorkOptions { MaxPlanSteps = 1 });

        CodePlan plan = await builder.BuildPlanAsync(RenamePrompt, "s1", _root);

        Assert.Single(plan.Steps);
    }

    [Fact]
    public async Task AiHelpOperation_RequiresAiHelpAndHasHandoffPrompt()
    {
        const string aiHelp = """[{"description":"Pick the name","operationType":"ai_help"}]""";
        FakeCodeWorkModel model = new(aiHelp);
        PlanBuilder builder = Create(model);

        CodePlan plan = await builder.BuildPlanAsync(RenamePrompt, "s1", _root);

        PlanStep step = Assert.Single(plan.Steps);
        Assert.True(step.RequiresAIHelp);
        Assert.Null(step.Operation);
        Assert.NotNull(step.AIHandoffPrompt);
        Assert.Contains("requires your input", step.AIHandoffPrompt);
    }

    [Fact]
    public async Task ModelThrows_YieldsEmptyPlanWithDefaultConfidence()
    {
        FakeCodeWorkModel model = new(new HttpRequestException("router down"));
        PlanBuilder builder = Create(model);

        CodePlan plan = await builder.BuildPlanAsync(RenamePrompt, "s1", _root);

        Assert.Empty(plan.Steps);
        Assert.Equal(0.5, plan.OverallConfidence);
    }

    [Fact]
    public async Task ModelReturnsNull_YieldsEmptyPlan()
    {
        FakeCodeWorkModel model = new((string?)null);
        PlanBuilder builder = Create(model);

        CodePlan plan = await builder.BuildPlanAsync(RenamePrompt, "s1", _root);

        Assert.Empty(plan.Steps);
    }

    [Fact]
    public async Task ResearchKind_PrependsResearchContext()
    {
        File.WriteAllText(Path.Combine(_root, "Widget.cs"), "class Widget { }");
        // Reply 1 is the draft-role score for Widget.cs; reply 2 is the planner's plan.
        FakeCodeWorkModel model = new("SCORE: 0.9\nSUMMARY: x", "[]");
        PlanBuilder builder = Create(model);

        CodePlan plan = await builder.BuildPlanAsync("investigate and explore how does it work", "s1", _root);

        Assert.Equal(PlanTaskKind.Research, plan.TaskKind);
        Assert.StartsWith("## Research Context", plan.OriginalPrompt, StringComparison.Ordinal);
        Assert.Equal(CodeWorkModelRole.Draft, model.Calls[0].Role);
    }

    [Fact]
    public async Task ParsedConfidence_IsAlways05_SoEveryStepNeedsAi()
    {
        // Characterization of finding 5: RawStep.Confidence is get-only, so System.Text.Json never sets it.
        // The JSON says 0.9, but the parsed step keeps 0.5 and falls below the 0.65 threshold.
        FakeCodeWorkModel model = new(OneStepJson);
        PlanBuilder builder = Create(model);

        CodePlan plan = await builder.BuildPlanAsync(RenamePrompt, "s1", _root);

        PlanStep step = Assert.Single(plan.Steps);
        Assert.Equal(0.5, step.Confidence);
        Assert.True(step.RequiresAIHelp);
    }
}
