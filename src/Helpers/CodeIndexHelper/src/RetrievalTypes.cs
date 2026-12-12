namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>One retrieval question and the files a good answer must contain. The query is kept in memory only.</summary>
public sealed record RetrievalCase(string Id, string Query, IReadOnlyList<string> ExpectedPaths);

/// <summary>Anything that answers a query with ranked file paths, best first.</summary>
public interface IRetriever
{
    IReadOnlyList<string> Search(string query, int k);
}

/// <summary>The outcome for one case. It carries no query text, so a report built from it cannot leak a commit message.</summary>
public sealed record CaseResult(string Id, int Expected, int Found, bool Hit);

/// <summary>Recall at k over a set of cases. MeanRecall is the average share of expected files found; HitRate is the share of cases with at least one.</summary>
public sealed record RecallReport(int K, int Cases, double MeanRecall, double HitRate, IReadOnlyList<CaseResult> Results);
