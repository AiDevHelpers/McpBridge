using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiDevHelpers.Data.Database.Configurations;

internal sealed class SavingsEntryConfiguration : IEntityTypeConfiguration<SavingsEntry>
{
    public void Configure(EntityTypeBuilder<SavingsEntry> builder)
    {
        _ = builder.HasKey(s => s.Id);
        _ = builder.Property(s => s.Root).IsRequired();
        _ = builder.Property(s => s.Tool).HasMaxLength(100).IsRequired();
        _ = builder.HasIndex(s => s.Root);
    }
}

