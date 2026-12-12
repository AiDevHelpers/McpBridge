using AiDevHelpers.Data.Database;
using AiDevHelpers.Data.Database.Sqlite;
using AiDevHelpers.Data.Database.Sqlite.Maintenance;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Xunit;

namespace AiDevHelpers.Data.Database.Sqlite.Tests;

public sealed class MaintenanceTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "maint-" + Guid.NewGuid().ToString("N"));

    public MaintenanceTests() => _ = Directory.CreateDirectory(_dir);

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

    private async Task<string> InitializeAsync(string name)
    {
        string path = Path.Combine(_dir, name);
        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddAiDevSqlite(path);
        await services.BuildServiceProvider().GetRequiredService<DatabaseInitializer>().InitializeAsync();
        return path;
    }

    [Fact]
    public async Task A_fresh_database_passes_the_integrity_check()
    {
        string path = await InitializeAsync("ok.db");

        Assert.Equal("ok", await DatabaseMaintenance.IntegrityCheckAsync(path));
    }

    [Fact]
    public async Task A_backup_is_a_readable_copy_with_the_migration_history()
    {
        string path = await InitializeAsync("source.db");
        string copy = Path.Combine(_dir, "copy.db");

        await DatabaseMaintenance.BackupAsync(path, copy);

        Assert.Equal("ok", await DatabaseMaintenance.IntegrityCheckAsync(copy));
        using SqliteConnection conn = new($"Data Source={copy}");
        conn.Open();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
        Assert.True((long)cmd.ExecuteScalar()! >= 1);
    }

    [Fact]
    public async Task A_file_that_is_not_a_database_fails_the_check()
    {
        string path = Path.Combine(_dir, "junk.db");
        File.WriteAllText(path, "this is not sqlite");

        await Assert.ThrowsAnyAsync<Exception>(() => DatabaseMaintenance.IntegrityCheckAsync(path));
    }
}

