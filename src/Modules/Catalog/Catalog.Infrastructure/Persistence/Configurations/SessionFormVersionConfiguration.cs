using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using Catalog.Domain.SessionForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Catalog.Infrastructure.Persistence.Configurations;

internal sealed class SessionFormVersionConfiguration : IEntityTypeConfiguration<SessionFormVersion>
{
    public void Configure(EntityTypeBuilder<SessionFormVersion> b)
    {
        b.ToTable("session_form_versions");
        b.HasKey(v => new { v.SessionFormId, v.Number });

        // The history of the entry has each change of it.
        b.Property(v => v.Content).HasColumnType("jsonb").IsRequired().IsNotAudited();
        b.HasOne<ReferenceDefinition>().WithMany().HasForeignKey(v => v.SessionFormId).OnDelete(DeleteBehavior.Restrict);
    }
}
