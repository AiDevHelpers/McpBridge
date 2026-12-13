using System.Text.Json;
using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Core;
using AiDevHelpers.Data.Database;
using AiDevHelpers.Data.Database.Sqlite;
using AiDevHelpers.MCP.Core.Sessions;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class SessionAndSavingsToolsTests : IDisposable
{
    private const string Root = "/repo/a";
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "session-tools-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDistiller _distiller = new();
    private readonly SessionTools _sessions;
    private readonly TokenEconomyTools _economy;

    public SessionAndSavingsToolsTests()
    {
        _ = Directory.CreateDirectory(_dir);
        string dbPath = Path.Combine(_dir, "aidev.db");
        IDbContextFactory<AiDevDbContext> factory = SqliteContextFactory.Factory(dbPath);
        new DatabaseInitializer(factory, new DatabaseLocation(dbPath), NullLogger<DatabaseInitializer>.Instance)
            .InitializeAsync().GetAwaiter().GetResult();
        IUnitOfWork uow = new UnitOfWork(factory, new WriteGate(TimeSpan.FromSeconds(5)), NullLogger<UnitOfWork>.Instance);
        _sessions = new SessionTools(new SessionStore(uow), new SavingsLedger(uow), _distiller);
        _economy = new TokenEconomyTools(new SavingsLedger(uow));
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

    private static string Long(int words) => string.Join(' ', Enumerable.Range(0, words).Select(i => "word" + i));

    [Fact(Timeout = 60000)]
    public async Task A_short_snapshot_restores_the_same_text()
    {
        _ = await _sessions.SessionSnapshot(Root, "before", "short context");

        using JsonDocument doc = JsonDocument.Parse(await _sessions.SessionRestore(Root, "before"));

        Assert.Equal("short context", doc.RootElement.GetProperty("text").GetString());
        Assert.Equal(0, _distiller.Calls);
    }

    [Fact(Timeout = 60000)]
    public async Task A_long_snapshot_is_distilled_and_full_restores_the_original()
    {
        string blob = Long(1200);
        _distiller.Reply = "short summary";

        _ = await _sessions.SessionSnapshot(Root, "big", blob);

        using JsonDocument quick = JsonDocument.Parse(await _sessions.SessionRestore(Root, "big"));
        using JsonDocument full = JsonDocument.Parse(await _sessions.SessionRestore(Root, "big", full: true));
        Assert.Equal("short summary", quick.RootElement.GetProperty("text").GetString());
        Assert.Equal(blob, full.RootElement.GetProperty("text").GetString());
        Assert.Equal(1, _distiller.Calls);
    }

    [Fact(Timeout = 60000)]
    public async Task A_failed_distill_stores_nothing()
    {
        _distiller.Fail = true;

        using JsonDocument doc = JsonDocument.Parse(await _sessions.SessionSnapshot(Root, "lost", Long(1200)));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        using JsonDocument restore = JsonDocument.Parse(await _sessions.SessionRestore(Root, "lost"));
        Assert.False(restore.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task A_distilled_snapshot_is_recorded_as_a_saving()
    {
        _distiller.Reply = "tiny";
        _ = await _sessions.SessionSnapshot(Root, "s", Long(1200));

        using JsonDocument doc = JsonDocument.Parse(await _economy.TokenSavingsReport(Root));

        JsonElement row = doc.RootElement.GetProperty("results")[0];
        Assert.Equal("session_snapshot", row.GetProperty("name").GetString());
        Assert.True(row.GetProperty("saved_tokens").GetInt64() > 0);
    }

    [Fact]
    public void Token_budget_reports_over_budget()
    {
        using JsonDocument doc = JsonDocument.Parse(_economy.TokenBudget(Long(100), threshold: 50));

        Assert.True(doc.RootElement.GetProperty("over_budget").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task Worth_keeping_needs_five_calls_before_it_judges()
    {
        _distiller.Reply = "x";
        for (int i = 0; i < 4; i++)
        {
            _ = await _sessions.SessionSnapshot(Root, "s" + i, Long(1200));
        }

        using JsonDocument doc = JsonDocument.Parse(await _economy.WorthKeeping(Root, "session_snapshot"));

        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("worth_it").ValueKind);
    }

    [Fact(Timeout = 60000)]
    public async Task Worth_keeping_says_yes_for_a_fast_high_saving_tool()
    {
        _distiller.Reply = "x";
        for (int i = 0; i < 5; i++)
        {
            _ = await _sessions.SessionSnapshot(Root, "s" + i, Long(1200));
        }

        using JsonDocument doc = JsonDocument.Parse(await _economy.WorthKeeping(Root, "session_snapshot"));

        Assert.True(doc.RootElement.GetProperty("worth_it").GetBoolean());
    }

    private sealed class FakeDistiller : ISessionDistiller
    {
        public string Reply { get; set; } = "summary";
        public bool Fail { get; set; }
        public int Calls { get; private set; }

        public Task<string> SummarizeAsync(string text, CancellationToken ct = default)
        {
            Calls++;
            return Fail ? throw new InvalidOperationException("model unavailable") : Task.FromResult(Reply);
        }
    }
}
