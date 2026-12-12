using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiDevHelpers.Data.Database.Configurations;

internal sealed class SessionSnapshotConfiguration : IEntityTypeConfiguration<SessionSnapshot>
{
    public void Configure(EntityTypeBuilder<SessionSnapshot> builder)
    {
        _ = builder.HasKey(s => s.Id);
        _ = builder.Property(s => s.Root).IsRequired();
        _ = builder.Property(s => s.Name).HasMaxLength(200).IsRequired();
        _ = builder.Property(s => s.Payload).IsRequired();
        _ = builder.HasIndex(s => new { s.Root, s.Name }).IsUnique();
    }
}

