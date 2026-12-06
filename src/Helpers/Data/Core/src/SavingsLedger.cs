using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;

namespace AiDevHelpers.Data.Core;

public sealed record SavingsReport(long TotalTokensSaved, int Calls);

/// <summary>Records token savings per root and reports the totals. Totals are computed in SQL.</summary>
public sealed class SavingsLedger(IUnitOfWork uow)
{
    public async Task RecordAsync(string root, string tool, long tokensSaved, CancellationToken ct = default)
    {
        _ = await uow.ExecuteAsync<int>(async (ctx, c) =>
        {
            AiDevDbContext db = (AiDevDbContext)ctx;
            db.SavingsEntries.Add(new SavingsEntry { Root = root, Tool = tool, TokensSaved = tokensSaved, RecordedUtc = DateTime.UtcNow });
            _ = await db.SaveChangesAsync(c);
            return 0;
        }, ct);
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

