using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class RecallEvaluatorTests
{
    private sealed class FixedRetriever(Dictionary<string, string[]> answers) : IRetriever
    {
        public IReadOnlyList<string> Search(string query, int k) => answers.TryGetValue(query, out var hits) ? hits : [];
    }

    [Fact]
    public void ComputesMeanRecallAndHitRate()
    {
        var retriever = new FixedRetriever(new Dictionary<string, string[]> { ["q1"] = ["a", "x", "y"], ["q2"] = ["x"] });
        var cases = new[]
        {
            new RetrievalCase("c1", "q1", ["a", "b"]),
            new RetrievalCase("c2", "q2", ["c"]),
        };

        var report = RecallEvaluator.Evaluate(retriever, cases, 3);

        Assert.Equal(2, report.Cases);
        Assert.Equal(3, report.K);
        Assert.Equal(0.25, report.MeanRecall, 3);
        Assert.Equal(0.5, report.HitRate, 3);
        Assert.Equal(new CaseResult("c1", 2, 1, true), report.Results[0]);
        Assert.Equal(new CaseResult("c2", 1, 0, false), report.Results[1]);
    }

    [Fact]
    public void IgnoresResultsBeyondK()
    {
        var retriever = new FixedRetriever(new Dictionary<string, string[]> { ["q"] = ["x", "a"] });

        var report = RecallEvaluator.Evaluate(retriever, [new RetrievalCase("c", "q", ["a"])], 1);

        Assert.Equal(0, report.MeanRecall, 3);
        Assert.False(report.Results[0].Hit);
    }

    [Fact]
    public void EmptyCaseListGivesZeroes()
    {
        var report = RecallEvaluator.Evaluate(new FixedRetriever(new Dictionary<string, string[]>()), [], 10);

        Assert.Equal(0, report.Cases);
        Assert.Equal(0, report.MeanRecall);
        Assert.Equal(0, report.HitRate);
    }
}
