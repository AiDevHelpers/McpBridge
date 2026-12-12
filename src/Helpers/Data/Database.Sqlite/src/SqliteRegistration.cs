using System.Data.Common;

using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AiDevHelpers.Data.Database.Sqlite;

/// <summary>Builds EF options for one SQLite file without DI, for callers that own their own context (the code index).</summary>
public static class SqliteContextFactory
{
    public static DbContextOptions<AiDevDbContext> Options(string filePath)
    {
        string full = Path.GetFullPath(filePath);
        string connection = new SqliteConnectionStringBuilder { DataSource = full, Pooling = false }.ToString();
        return new DbContextOptionsBuilder<AiDevDbContext>()
            .UseSqlite(connection, b => b.MigrationsAssembly(typeof(SqliteContextFactory).Assembly.GetName().Name))
            .AddInterceptors(new SqliteRegistration.BusyTimeoutInterceptor())
            .Options;
    }

    public static IDbContextFactory<AiDevDbContext> Factory(string filePath) => new OptionsFactory(Options(filePath));

    private sealed class OptionsFactory(DbContextOptions<AiDevDbContext> options) : IDbContextFactory<AiDevDbContext>
    {
        public AiDevDbContext CreateDbContext() => new(options);
    }
}

public static class SqliteRegistration
{
    /// <summary>SQLite busy timeout, applied to every connection. Must exceed <see cref="WriteQueueTimeout" />.</summary>
    public static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(5);

    /// <summary>How long a write waits for the gate before failing with <see cref="DataQueueTimeoutException" />.</summary>
    public static readonly TimeSpan WriteQueueTimeout = TimeSpan.FromSeconds(4.5);

    public static IServiceCollection AddAiDevSqlite(this IServiceCollection services, string filePath)
    {
        _ = services.AddSingleton(new DatabaseLocation(Path.GetFullPath(filePath)));
        _ = services.AddSingleton<BusyTimeoutInterceptor>();
        _ = services.AddDbContextFactory<AiDevDbContext>((sp, options) => options
            .UseSqlite($"Data Source={Path.GetFullPath(filePath)}", b => b.MigrationsAssembly(typeof(SqliteRegistration).Assembly.GetName().Name))
            .AddInterceptors(sp.GetRequiredService<BusyTimeoutInterceptor>()));
        _ = services.AddSingleton(new WriteGate(WriteQueueTimeout));
        _ = services.AddSingleton<IUnitOfWork, UnitOfWork>();
        _ = services.AddSingleton<DatabaseInitializer>();
        return services;
    }

    internal sealed class BusyTimeoutInterceptor : DbConnectionInterceptor
    {
        private static string Sql => $"PRAGMA busy_timeout = {(int)BusyTimeout.TotalMilliseconds};";

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            using DbCommand cmd = connection.CreateCommand();
            cmd.CommandText = Sql;
            _ = cmd.ExecuteNonQuery();
        }

        public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            await using DbCommand cmd = connection.CreateCommand();
            cmd.CommandText = Sql;
            _ = await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}

