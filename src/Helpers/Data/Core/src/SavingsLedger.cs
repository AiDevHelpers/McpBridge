using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;

namespace AiDevHelpers.Data.Core;

public sealed record SavingsReport(long TotalTokensSaved, int Calls);

/// <summary>One tool's savings over a window. PctSaved is saved over raw, in percent.</summary>
public sealed record SavingsAggregate(string Name, int Calls, long RawTokens, long DistilledTokens, long SavedTokens, double PctSaved, double AvgDurationMs);

/// <summary>Worth-it verdict for one tool. WorthIt is null when there are too few calls to judge.</summary>
public sealed record SavingsVerdict(bool? WorthIt, string Reason);

public static class SavingsJudge
{
    public const int MinCalls = 5;
    public const double MinPct = 30;
    public const double MaxMs = 4000;

    public static SavingsVerdict Judge(SavingsAggregate row)
    {
        if (row.Calls < MinCalls)
        {
            return new SavingsVerdict(null, $"not enough calls yet ({row.Calls} < {MinCalls}) to judge");
        }

        if (row.PctSaved < MinPct)
        {
            return new SavingsVerdict(false, $"only {row.PctSaved:F1}% saved, below {MinPct}% threshold");
        }

        if (row.AvgDurationMs > MaxMs)
        {
            return new SavingsVerdict(false, $"avg {row.AvgDurationMs:F0}ms per call exceeds {MaxMs}ms threshold");
        }

        return new SavingsVerdict(true, $"{row.PctSaved:F1}% saved at {row.AvgDurationMs:F0}ms avg - clears both thresholds");
    }
}

/// <summary>Records token savings per root and reports the totals. Totals are computed in SQL.</summary>
public sealed class SavingsLedger(IUnitOfWork uow)
{
    public async Task RecordAsync(string root, string tool, long rawTokens, long distilledTokens, int durationMs, CancellationToken ct = default)
    {
        _ = await uow.ExecuteAsync<int>(async (ctx, c) =>
        {
            AiDevDbContext db = (AiDevDbContext)ctx;
            db.SavingsEntries.Add(new SavingsEntry
            {
                Root = root,
                Tool = tool,
                RawTokens = rawTokens,
                DistilledTokens = distilledTokens,
                TokensSaved = rawTokens - distilledTokens,
                DurationMs = durationMs,
                RecordedUtc = DateTime.UtcNow,
            });
            _ = await db.SaveChangesAsync(c);
            return 0;
        }, ct);
    }

    /// <summary>Per-tool totals since a time, ranked by tokens saved. Averages and percentages are computed here.</summary>
    public Task<IReadOnlyList<SavingsAggregate>> GroupAsync(string root, DateTime sinceUtc, CancellationToken ct = default) =>
        uow.ReadAsync(async (ctx, c) =>
        {
            List<SavingsEntry> rows = await ((AiDevDbContext)ctx).SavingsEntries
                .Where(s => s.Root == root && s.RecordedUtc >= sinceUtc)
                .ToListAsync(c);
            IReadOnlyList<SavingsAggregate> result = rows
                .GroupBy(r => r.Tool, StringComparer.Ordinal)
                .Select(g => Aggregate(g.Key, g.ToList()))
                .OrderByDescending(a => a.SavedTokens)
                .ToList();
            return result;
        }, ct);

    private static SavingsAggregate Aggregate(string name, List<SavingsEntry> rows)
    {
        long raw = rows.Sum(r => r.RawTokens);
        long distilled = rows.Sum(r => r.DistilledTokens);
        long saved = rows.Sum(r => r.TokensSaved);
        double pct = raw > 0 ? saved * 100.0 / raw : 0;
        double avgMs = rows.Average(r => (double)r.DurationMs);
        return new SavingsAggregate(name, rows.Count, raw, distilled, saved, pct, avgMs);
    }

    public Task<SavingsReport> ReportAsync(string root, CancellationToken ct = default) =>
        uow.ReadAsync(async (ctx, c) =>
        {
            IQueryable<SavingsEntry> rows = ((AiDevDbContext)ctx).SavingsEntries.Where(s => s.Root == root);
            long total = await rows.SumAsync(s => s.TokensSaved, c);
            int calls = await rows.CountAsync(c);
            return new SavingsReport(total, calls);
        }, ct);
}

