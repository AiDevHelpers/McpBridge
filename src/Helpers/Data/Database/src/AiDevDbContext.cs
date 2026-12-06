using AiDevHelpers.Data.Common;

using Microsoft.EntityFrameworkCore;

namespace AiDevHelpers.Data.Database;

/// <summary>The one main context: every DbSet lives here. Provider-neutral; the caller chooses the provider.</summary>
public sealed class AiDevDbContext(DbContextOptions<AiDevDbContext> options) : DbContext(options), IUnitOfWorkContext
{
    public DbSet<StorageProbe> Probes => Set<StorageProbe>();

    public DbSet<IndexChunk> Chunks => Set<IndexChunk>();

    public DbSet<SessionSnapshot> Sessions => Set<SessionSnapshot>();

    public DbSet<SavingsEntry> SavingsEntries => Set<SavingsEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AiDevDbContext).Assembly);
    }
}

