namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Scores a retriever against cases: recall at k and hit rate.</summary>
public static class RecallEvaluator
{
    public static RecallReport Evaluate(IRetriever retriever, IReadOnlyList<RetrievalCase> cases, int k)
    {
        var results = new List<CaseResult>(cases.Count);
        var recallSum = 0.0;

        foreach (var testCase in cases)
        {
            var top = new HashSet<string>(retriever.Search(testCase.Query, k).Take(k), StringComparer.OrdinalIgnoreCase);
            var expected = testCase.ExpectedPaths.Count;
            var found = testCase.ExpectedPaths.Count(path => top.Contains(path));

            recallSum += expected == 0 ? 0 : (double)found / expected;
            results.Add(new CaseResult(testCase.Id, expected, found, found > 0));
        }

        var count = results.Count;
        var hits = results.Count(result => result.Hit);
        return new RecallReport(k, count, count == 0 ? 0 : recallSum / count, count == 0 ? 0 : (double)hits / count, results);
    }
}
