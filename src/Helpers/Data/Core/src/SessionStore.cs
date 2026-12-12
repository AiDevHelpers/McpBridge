using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;

namespace AiDevHelpers.Data.Core;

/// <summary>Named context snapshots per root. Saving an existing name replaces it.</summary>
public sealed class SessionStore(IUnitOfWork uow)
{
    public async Task SaveAsync(string root, string name, string payload, CancellationToken ct = default)
    {
        _ = await uow.ExecuteAsync<int>(async (ctx, c) =>
        {
            AiDevDbContext db = (AiDevDbContext)ctx;
            SessionSnapshot? existing = await db.Sessions.FirstOrDefaultAsync(s => s.Root == root && s.Name == name, c);
            if (existing is null)
            {
                db.Sessions.Add(new SessionSnapshot { Root = root, Name = name, Payload = payload, CreatedUtc = DateTime.UtcNow });
            }
            else
            {
                existing.Payload = payload;
                existing.CreatedUtc = DateTime.UtcNow;
            }

            _ = await db.SaveChangesAsync(c);
            return 0;
        }, ct);
    }

    public Task<string?> RestoreAsync(string root, string name, CancellationToken ct = default) =>
        uow.ReadAsync((ctx, c) => ((AiDevDbContext)ctx).Sessions
            .Where(s => s.Root == root && s.Name == name)
            .Select(s => (string?)s.Payload)
            .FirstOrDefaultAsync(c), ct);
}

