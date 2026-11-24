using BuildingBlocks.Auditing;
using Catalog.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Catalog.Infrastructure.Persistence.Configurations;

internal sealed class BranchServiceConfiguration : IEntityTypeConfiguration<BranchService>
{
    public void Configure(EntityTypeBuilder<BranchService> b)
    {
        b.ToTable("branch_services");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Kind).HasConversion<short>();
        b.Property(s => s.Status).HasConversion<short>();
        b.Property(s => s.NoteAr).HasMaxLength(500);
        b.Property(s => s.NoteEn).HasMaxLength(500);
        b.Property(s => s.Version).IsRowVersion().IsNotAudited();
        b.HasIndex(s => new { s.BranchId, s.Kind, s.DefinitionId }).IsUnique();
        b.HasIndex(s => new { s.Kind, s.DefinitionId });
    }
}
