using System.Data.Common;

using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace AiDevHelpers.Data.Database.Sqlite;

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

    private sealed class BusyTimeoutInterceptor : DbConnectionInterceptor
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

