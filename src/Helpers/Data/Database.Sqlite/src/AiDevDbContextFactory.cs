using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AiDevHelpers.Data.Database.Sqlite;

/// <summary>Design-time context for <c>dotnet ef</c> only. The runtime path uses <see cref="SqliteRegistration" />.</summary>
public sealed class AiDevDbContextFactory : IDesignTimeDbContextFactory<AiDevDbContext>
{
    public AiDevDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<AiDevDbContext> builder = new();
        _ = builder.UseSqlite("Data Source=design-time.db", b => b.MigrationsAssembly(typeof(AiDevDbContextFactory).Assembly.GetName().Name));
        return new AiDevDbContext(builder.Options);
    }
}

