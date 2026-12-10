using Organization.Domain.Branches;
using BuildingBlocks.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Organization.Infrastructure.Persistence.Configurations;

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> builder)
    {
        builder.ToTable("branches");
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.Property(b => b.Code).HasMaxLength(Branch.CodeMaxLength).IsRequired();
        builder.Property(b => b.NameAr).HasMaxLength(Branch.NameMaxLength).IsRequired();
        builder.Property(b => b.NameEn).HasMaxLength(Branch.NameMaxLength).IsRequired();
        builder.Property(b => b.City).HasMaxLength(Branch.CityMaxLength).IsRequired();
        builder.Property(b => b.Email).HasMaxLength(256);
        builder.Property(b => b.PhoneNumber).HasMaxLength(32);
        builder.Property(b => b.Address).HasMaxLength(500);
        builder.Property(b => b.LogoKey).HasMaxLength(200);
        builder.Property(b => b.Version).IsRowVersion().IsNotAudited();
        builder.ToTable(t => t.HasCheckConstraint("ck_branches_code", $"\"Code\" ~ '{Branch.CodePattern}'"));

        builder.HasIndex(b => b.Code).IsUnique();
        builder.HasIndex(b => b.IsActive);
        builder.HasIndex(b => b.City).HasDatabaseName("ix_branches_city");
        builder.HasIndex(b => b.ManagerUserId).HasDatabaseName("ix_branches_manager_user_id");
    }
}
