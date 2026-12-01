using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using System.Net.Http;

using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class TaskClassifierTests
{
    private static TaskClassifier Create(FakeCodeWorkModel model, double? threshold = null) =>
        new(model, Options.Create(threshold is null ? new CodeWorkOptions() : new CodeWorkOptions { ModelCallThreshold = threshold.Value }),
            NullLogger<TaskClassifier>.Instance);

    [Fact]
    public async Task HighKeywordScore_SkipsTheModel()
    {
        FakeCodeWorkModel model = new();
        TaskClassifier classifier = Create(model);

        (PlanTaskKind kind, double confidence) = await classifier.ClassifyAsync("rename and relocate the class");

        Assert.Equal(PlanTaskKind.Rename, kind);
        Assert.True(confidence >= 0.55);
        Assert.Empty(model.Calls);
    }

    [Fact]
    public async Task LowScore_CallsModelWithPlannerRole_AndParsesKind()
    {
        FakeCodeWorkModel model = new("BugFix");
        TaskClassifier classifier = Create(model);

        (PlanTaskKind kind, double confidence) = await classifier.ClassifyAsync("something vague");

        Assert.Equal((PlanTaskKind.BugFix, 0.8), (kind, confidence));
        Assert.Single(model.Calls);
        Assert.Equal(CodeWorkModelRole.Planner, model.Calls[0].Role);
    }

    [Fact]
    public async Task ModelReturnsNull_FallsBackToTier1Result()
    {
        FakeCodeWorkModel model = new((string?)null);
        TaskClassifier classifier = Create(model);

        (PlanTaskKind kind, double confidence) = await classifier.ClassifyAsync("something vague");

        Assert.Equal((PlanTaskKind.General, 0.0), (kind, confidence));
    }

    [Fact]
    public async Task ModelThrows_FallsBackToTier1Result()
    {
        FakeCodeWorkModel model = new(new HttpRequestException("router down"));
        TaskClassifier classifier = Create(model);

        (PlanTaskKind kind, double confidence) = await classifier.ClassifyAsync("something vague");

        Assert.Equal((PlanTaskKind.General, 0.0), (kind, confidence));
    }

    [Fact]
    public async Task ModelReturnsGarbage_FallsBackToTier1Result()
    {
        FakeCodeWorkModel model = new("definitely not a kind");
        TaskClassifier classifier = Create(model);

        (PlanTaskKind kind, double confidence) = await classifier.ClassifyAsync("something vague");

        Assert.Equal((PlanTaskKind.General, 0.0), (kind, confidence));
    }

    [Fact]
    public async Task ThresholdFromOptions_IsHonored()
    {
        FakeCodeWorkModel model = new("BugFix");
        TaskClassifier classifier = Create(model, threshold: 0);

        _ = await classifier.ClassifyAsync("something vague");

        Assert.Empty(model.Calls);
    }
}
