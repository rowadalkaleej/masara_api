using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using Catalog.Domain.Checklists;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Catalog.Infrastructure.Persistence.Configurations;

internal sealed class ChecklistVersionConfiguration : IEntityTypeConfiguration<ChecklistVersion>
{
    public void Configure(EntityTypeBuilder<ChecklistVersion> b)
    {
        b.ToTable("checklist_versions");
        b.HasKey(v => new { v.ChecklistId, v.Number });
        b.Property(v => v.Items).HasColumnType("jsonb").IsRequired();
        b.Property(v => v.Content).HasColumnType("jsonb").IsNotAudited();
        b.Property(v => v.Version).IsRowVersion().IsNotAudited();
        b.HasOne<ReferenceDefinition>().WithMany().HasForeignKey(v => v.ChecklistId).OnDelete(DeleteBehavior.Restrict);
    }
}
