using Microsoft.EntityFrameworkCore;

namespace AiDevHelpers.Data.Database.Tests;

/// <summary>Creates contexts from fixed options and counts how many were opened.</summary>
internal sealed class CountingContextFactory(DbContextOptions<AiDevDbContext> options) : IDbContextFactory<AiDevDbContext>
{
    public int Created { get; set; }

    public AiDevDbContext CreateDbContext()
    {
        Created++;
        return new AiDevDbContext(options);
    }
}

