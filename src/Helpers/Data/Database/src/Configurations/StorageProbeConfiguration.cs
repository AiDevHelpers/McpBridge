using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiDevHelpers.Data.Database.Configurations;

internal sealed class StorageProbeConfiguration : IEntityTypeConfiguration<StorageProbe>
{
    public void Configure(EntityTypeBuilder<StorageProbe> builder)
    {
        _ = builder.HasKey(p => p.Id);
        _ = builder.Property(p => p.Value).HasMaxLength(200).IsRequired();
    }
}

