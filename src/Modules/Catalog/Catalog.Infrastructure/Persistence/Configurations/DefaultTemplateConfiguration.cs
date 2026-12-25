using BuildingBlocks.Definitions;
using Catalog.Domain.AgeRanges;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Catalog.Infrastructure.Persistence.Configurations;

internal sealed class DefaultTemplateConfiguration : IEntityTypeConfiguration<DefaultTemplate>
{
    public void Configure(EntityTypeBuilder<DefaultTemplate> b)
    {
        b.ToTable("age_range_default_templates");
        b.HasKey(m => m.AgeRangeId);
        b.Property(m => m.AgeRangeId).ValueGeneratedNever();
        b.HasOne<ReferenceDefinition>().WithOne().HasForeignKey<DefaultTemplate>(m => m.AgeRangeId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ReferenceDefinition>().WithMany().HasForeignKey(m => m.TemplateId).OnDelete(DeleteBehavior.Restrict);
    }
}
