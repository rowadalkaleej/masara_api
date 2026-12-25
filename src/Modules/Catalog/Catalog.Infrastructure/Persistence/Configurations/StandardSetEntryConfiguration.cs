using BuildingBlocks.Definitions;
using Catalog.Domain.StandardSet;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Catalog.Infrastructure.Persistence.Configurations;

internal sealed class StandardSetEntryConfiguration : IEntityTypeConfiguration<StandardSetEntry>
{
    public void Configure(EntityTypeBuilder<StandardSetEntry> b)
    {
        b.ToTable("standard_set_entries");
        b.HasKey(e => e.DefinitionId);
        b.Property(e => e.DefinitionId).ValueGeneratedNever();
        b.HasOne<ReferenceDefinition>().WithOne().HasForeignKey<StandardSetEntry>(e => e.DefinitionId).OnDelete(DeleteBehavior.Cascade);
    }
}
