using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiDevHelpers.Data.Database.Configurations;

internal sealed class IndexChunkConfiguration : IEntityTypeConfiguration<IndexChunk>
{
    public void Configure(EntityTypeBuilder<IndexChunk> builder)
    {
        _ = builder.HasKey(c => c.Id);
        _ = builder.Property(c => c.Root).IsRequired();
        _ = builder.Property(c => c.RelativePath).IsRequired();
        _ = builder.Property(c => c.Text).IsRequired();
        _ = builder.Property(c => c.ContentHash).HasMaxLength(64).IsRequired();
        _ = builder.Property(c => c.Embedding).IsRequired();
        _ = builder.HasIndex(c => new { c.Root, c.RelativePath, c.StartLine }).IsUnique();
    }
}

