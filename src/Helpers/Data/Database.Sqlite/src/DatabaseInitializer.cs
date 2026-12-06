using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.Data.Database.Sqlite;

/// <summary>Creates or migrates the database file. Runs the steps of the pattern, in order.</summary>
public sealed class DatabaseInitializer(IDbContextFactory<AiDevDbContext> factory, DatabaseLocation location, ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        try
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(location.FilePath)!);
            await using AiDevDbContext db = factory.CreateDbContext();

            // 1. Refuse applied migrations this build does not know.
            string[] applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToArray();
            string[] known = db.Database.GetMigrations().ToArray();
            string[] unknown = applied.Except(known).ToArray();
            if (unknown.Length > 0)
            {
                throw new UnknownMigrationException(unknown);
            }

            // 2. Back up a non-empty file before it is migrated.
            bool pending = (await db.Database.GetPendingMigrationsAsync(ct)).Any();
            if (pending && File.Exists(location.FilePath) && new FileInfo(location.FilePath).Length > 0)
            {
                await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);", ct);
                string backup = $"{location.FilePath}.bak-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
                File.Copy(location.FilePath, backup);
                logger.LogInformation("Database backed up before migration");
            }

            // 3. Apply migrations.
            await db.Database.MigrateAsync(ct);

            // 4. Seed versioned reference data: none exists yet.

            // 5. WAL mode, then statistics.
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
            await db.Database.ExecuteSqlRawAsync("ANALYZE;", ct);

            // 6. Done.
            logger.LogInformation("Database ready");
        }
        catch (Exception ex)
        {
            logger.LogError("Database initialization failed: {Type}: {Message}", ex.GetType().Name, ex.Message);
            throw;
        }
    }
}

