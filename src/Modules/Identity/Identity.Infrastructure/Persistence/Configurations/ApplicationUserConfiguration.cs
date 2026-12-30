using BuildingBlocks.Auditing;
using BuildingBlocks.Persistence;
using Identity.Domain.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharedKernel.People;

namespace Identity.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.ToTable("users");
        // What a sign-in writes has its own table, so that a sign-in does not change the version (xmin) of the user: it would
        // refuse an administrator who opened the user before it. UserLock keeps the sign-ins of one user apart.
        builder.SplitToTable("user_sign_ins", t =>
        {
            t.Property(u => u.AccessFailedCount);
            t.Property(u => u.LockoutEnd);
            t.Property(u => u.LastSignInAt);
        });

        builder.Property(u => u.FullName).HasMaxLength(ApplicationUser.FullNameMaxLength).IsRequired();
        builder.Property(u => u.Email).HasMaxLength(ApplicationUser.EmailMaxLength).IsRequired();
        builder.Property(u => u.NormalizedEmail).HasMaxLength(ApplicationUser.EmailMaxLength).IsRequired();
        builder.Property(u => u.UserName).HasMaxLength(ApplicationUser.EmailMaxLength).IsRequired();
        builder.Property(u => u.NormalizedUserName).HasMaxLength(ApplicationUser.EmailMaxLength).IsRequired();
        builder.Property(u => u.PhoneNumber).HasMaxLength(32);
        builder.Property(u => u.ProfileImageKey).HasMaxLength(200);
        builder.Property(u => u.PreferredLanguage).HasMaxLength(5);
        builder.Property(u => u.FullNameEn).HasMaxLength(ApplicationUser.FullNameMaxLength);
        builder.Property(u => u.Gender).HasConversion<short>();
        builder.Property(u => u.EmployeeCode).HasMaxLength(ApplicationUser.EmployeeCodeMaxLength);
        builder.Property(u => u.NationalId).HasMaxLength(ApplicationUser.NationalIdMaxLength);
        builder.Property(u => u.JobTitle).HasMaxLength(ApplicationUser.JobTitleMaxLength);
        builder.Property(u => u.Qualification).HasMaxLength(ApplicationUser.QualificationMaxLength);
        foreach (string part in new[] { "FirstNameAr", "FatherNameAr", "GrandfatherNameAr", "FamilyNameAr", "FirstNameEn", "FatherNameEn", "GrandfatherNameEn", "FamilyNameEn" })
        {
            builder.Property<string?>(part).HasMaxLength(ApplicationUser.NamePartMaxLength);
        }

        builder.Property(u => u.IdType).HasConversion<short>();
        builder.Property(u => u.Employer).HasMaxLength(ApplicationUser.EmployerMaxLength);
        builder.Property(u => u.AlternatePhone).HasMaxLength(ApplicationUser.PhoneMaxLength);
        builder.Property(u => u.HomePhone).HasMaxLength(ApplicationUser.PhoneMaxLength);
        builder.Property(u => u.WorkPhone).HasMaxLength(ApplicationUser.PhoneMaxLength);
        // Derived from PhoneNumber, which is audited.
        builder.Property(u => u.NormalizedPhone).HasMaxLength(PhoneNumbers.MaxLength).IsNotAudited();
        builder.ComplexProperty(u => u.Address, a => a.MapNationalAddress());
        builder.Property(u => u.SecurityStamp).IsRequired();
        builder.Property(u => u.ConcurrencyStamp).IsRequired();

        // Security noise: recorded as security events, not as audit rows.
        builder.Property(u => u.AccessFailedCount).IsNotAudited();
        builder.Property(u => u.LockoutEnd).IsNotAudited();
        builder.Property(u => u.LastSignInAt).IsNotAudited();
        // A cache key, bumped set-based for every user of a changed role; the cause is audited on the role.
        builder.Property(u => u.AccessStamp).IsNotAudited();
        // Never changes, and the entry of the creation says it by its path.
        builder.Property(u => u.MadeForGuardian).IsNotAudited();
        builder.Property(u => u.Version).IsRowVersion().IsNotAudited();

        // Identity maps NormalizedEmail as a plain index; the sign-in identifier must be unique.
        builder.HasIndex(u => u.NormalizedEmail).IsUnique().HasDatabaseName("ux_users_normalized_email");
        builder.HasIndex(u => u.IsActive).HasDatabaseName("ix_users_is_active");
        // One organization, so the employee code is unique across the table.
        builder.HasIndex(u => u.EmployeeCode).IsUnique().HasFilter("\"EmployeeCode\" IS NOT NULL").HasDatabaseName("ux_users_employee_code");
        // Named indexes: a second unnamed HasIndex on NormalizedEmail would reconfigure the unique one.
        // Students plan: a parent is found by ID number and signs in with the phone, so both are unique when set.
        builder.HasIndex(u => u.NationalId).IsUnique().HasFilter("\"NationalId\" IS NOT NULL").HasDatabaseName("ux_users_national_id");
        builder.HasIndex(u => u.NormalizedPhone).IsUnique().HasFilter("\"NormalizedPhone\" IS NOT NULL").HasDatabaseName("ux_users_normalized_phone");
        builder.HasIndex(u => u.FullName, "ix_users_full_name_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");
        builder.HasIndex(u => u.NormalizedEmail, "ix_users_normalized_email_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");
    }
}

/// <summary>ASP.NET Core Identity's support tables, renamed to the schema's snake_case. Empty in release 1
/// (no external logins, no 2FA), kept so either can be added without a schema redesign.</summary>
internal sealed class IdentitySupportTablesConfiguration :
    IEntityTypeConfiguration<IdentityUserClaim<Guid>>,
    IEntityTypeConfiguration<IdentityUserLogin<Guid>>,
    IEntityTypeConfiguration<IdentityUserToken<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserClaim<Guid>> builder) => builder.ToTable("user_claims");

    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> builder) => builder.ToTable("user_logins");

    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> builder) => builder.ToTable("user_tokens");
}
