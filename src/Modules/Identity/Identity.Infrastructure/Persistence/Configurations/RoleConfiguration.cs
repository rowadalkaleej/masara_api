using BuildingBlocks.Auditing;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("roles", t =>
        {
            t.HasCheckConstraint("ck_roles_level", "\"Level\" IN ('Platform', 'Company', 'Branch')");
            t.HasCheckConstraint("ck_roles_owner_scope_type", "\"OwnerScopeType\" IN ('Platform', 'Company')");
            t.HasCheckConstraint("ck_roles_owner_scope_id", "(\"OwnerScopeType\" = 'Platform') = (\"OwnerScopeId\" IS NULL)");
            t.HasCheckConstraint("ck_roles_platform_level_owner", "\"Level\" <> 'Platform' OR \"OwnerScopeType\" = 'Platform'");
        });

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.NameAr).HasMaxLength(Role.NameMaxLength).IsRequired();
        builder.Property(r => r.NameEn).HasMaxLength(Role.NameMaxLength).IsRequired();
        builder.Property(r => r.NormalizedName).HasMaxLength(Role.NameMaxLength).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(Role.DescriptionMaxLength);
        builder.Property(r => r.SystemKey).HasMaxLength(50);
        builder.Property(r => r.Level).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.OwnerScopeType).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.Version).IsRowVersion().IsNotAudited();

        builder.HasMany(r => r.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(r => r.Permissions).HasField("permissions").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(r => new { r.OwnerScopeType, r.OwnerScopeId, r.NormalizedName })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasDatabaseName("ux_roles_owner_name");
        builder.HasIndex(r => r.SystemKey).IsUnique().HasDatabaseName("ux_roles_system_key");
        builder.HasIndex(r => r.IsActive);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("role_permissions");
        builder.HasKey(p => new { p.RoleId, p.PermissionCode });
        builder.Property(p => p.PermissionCode).HasMaxLength(RolePermission.CodeMaxLength);
        builder.HasIndex(p => p.PermissionCode);
    }
}

internal sealed class SystemRoleDefaultGrantConfiguration : IEntityTypeConfiguration<SystemRoleDefaultGrant>
{
    public void Configure(EntityTypeBuilder<SystemRoleDefaultGrant> builder)
    {
        builder.ToTable("system_role_default_grants");
        builder.HasKey(g => new { g.RoleId, g.PermissionCode });
        builder.Property(g => g.PermissionCode).HasMaxLength(RolePermission.CodeMaxLength);
        builder.HasOne<Role>().WithMany().HasForeignKey(g => g.RoleId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class UserRoleAssignmentConfiguration : IEntityTypeConfiguration<UserRoleAssignment>
{
    public void Configure(EntityTypeBuilder<UserRoleAssignment> builder)
    {
        builder.ToTable("user_role_assignments", t =>
        {
            t.HasCheckConstraint("ck_user_role_assignments_scope_type", "\"ScopeType\" IN ('Platform', 'Company', 'Branch')");
            t.HasCheckConstraint("ck_user_role_assignments_scope_id", "(\"ScopeType\" = 'Platform') = (\"ScopeId\" IS NULL)");
        });

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.ScopeType).HasConversion<string>().HasMaxLength(16);

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Role>().WithMany().HasForeignKey(a => a.RoleId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => new { a.UserId, a.RoleId, a.ScopeType, a.ScopeId })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasDatabaseName("ux_user_role_assignments_user_role_scope");
        builder.HasIndex(a => new { a.ScopeType, a.ScopeId });
        builder.HasIndex(a => a.RoleId);
    }
}
