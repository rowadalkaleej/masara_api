using BuildingBlocks.Auditing;
using Configuration.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Configuration.Infrastructure.Persistence.Configurations;

internal sealed class GuardianPortalChangeConfiguration : IEntityTypeConfiguration<GuardianPortalChange>
{
    public void Configure(EntityTypeBuilder<GuardianPortalChange> builder)
    {
        builder.ToTable("guardian_portal_changes", t => t.HasCheckConstraint("ck_guardian_portal_changes_change",
            SettingDefinitionConfiguration.InList("Change", [GuardianPortalChange.Closed, GuardianPortalChange.NoteChanged, GuardianPortalChange.Opened])));
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        // Known only after the insert, so the audit entry could not have it.
        builder.Property(c => c.Number).UseIdentityAlwaysColumn().IsNotAudited();
        builder.Property(c => c.Change).HasMaxLength(20).IsRequired();
        builder.Property(c => c.NoteAr).HasMaxLength(GuardianPortalChange.NoteMaxLength);
        builder.Property(c => c.NoteEn).HasMaxLength(GuardianPortalChange.NoteMaxLength);
        builder.HasIndex(c => c.Number).IsUnique().HasDatabaseName("ux_guardian_portal_changes_number");
    }
}
