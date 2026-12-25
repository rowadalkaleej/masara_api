using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using Catalog.Domain.OwnText;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Catalog.Infrastructure.Persistence.Configurations;

internal sealed class OwnTextObjectiveConfiguration : IEntityTypeConfiguration<OwnTextObjective>
{
    public void Configure(EntityTypeBuilder<OwnTextObjective> b)
    {
        // The wording has no maximum length: the approval is not refused for a text the catalog finds too long, only
        // adding it as it is.
        b.ToTable("own_text_objectives");
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.Property(o => o.Decision).HasConversion<short?>();
        b.Property(o => o.Version).IsRowVersion().IsNotAudited();
        b.HasOne<ReferenceDefinition>().WithMany().HasForeignKey(o => o.SkillItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ReferenceDefinition>().WithMany().HasForeignKey(o => o.ObjectiveId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(o => o.ApprovedAt).HasFilter("\"Decision\" IS NULL").HasDatabaseName("ix_own_text_objectives_waiting");
    }
}
