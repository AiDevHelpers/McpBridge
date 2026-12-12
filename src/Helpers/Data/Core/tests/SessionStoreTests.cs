using AiDevHelpers.Data.Database;
using AiDevHelpers.Data.Database.Sqlite;
using AiDevHelpers.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AiDevHelpers.Data.Core.Tests;

public sealed class SessionStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "sessions-" + Guid.NewGuid().ToString("N"));
    private readonly SessionStore _sessions;
    private readonly SavingsLedger _savings;

    public SessionStoreTests()
    {
        _ = Directory.CreateDirectory(_dir);
        string dbPath = Path.Combine(_dir, "data.db");
        IDbContextFactory<AiDevDbContext> factory = SqliteContextFactory.Factory(dbPath);
        new DatabaseInitializer(factory, new DatabaseLocation(dbPath), NullLogger<DatabaseInitializer>.Instance).InitializeAsync().GetAwaiter().GetResult();
        IUnitOfWork uow = new UnitOfWork(factory, new WriteGate(TimeSpan.FromSeconds(5)), NullLogger<UnitOfWork>.Instance);
        _sessions = new SessionStore(uow);
        _savings = new SavingsLedger(uow);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Test cleanup only.
        }
    }

    [Fact]
    public async Task A_snapshot_restores_byte_for_byte()
    {
        const string payload = "{\"open\":[\"a.cs\"],\"notes\":\"line1\\nline2\"}";
        await _sessions.SaveAsync("/repo", "before-refactor", payload);

        string? restored = await _sessions.RestoreAsync("/repo", "before-refactor");

        Assert.Equal(payload, restored);
    }

    [Fact]
    public async Task Saving_a_name_twice_replaces_the_snapshot()
    {
        await _sessions.SaveAsync("/repo", "s", "one");
        await _sessions.SaveAsync("/repo", "s", "two");

        Assert.Equal("two", await _sessions.RestoreAsync("/repo", "s"));
    }

    [Fact]
    public async Task Restoring_an_unknown_name_returns_null()
    {
        Assert.Null(await _sessions.RestoreAsync("/repo", "missing"));
    }

    [Fact]
    public async Task A_recorded_saving_is_read_back_by_the_report()
    {
        await _savings.RecordAsync("/repo", "build_adaptive_context", rawTokens: 1500, distilledTokens: 300, durationMs: 40);
        await _savings.RecordAsync("/repo", "semantic_grep", rawTokens: 400, distilledTokens: 100, durationMs: 5);

        SavingsReport report = await _savings.ReportAsync("/repo");

        Assert.Equal(1500, report.TotalTokensSaved);
        Assert.Equal(2, report.Calls);
    }
}

