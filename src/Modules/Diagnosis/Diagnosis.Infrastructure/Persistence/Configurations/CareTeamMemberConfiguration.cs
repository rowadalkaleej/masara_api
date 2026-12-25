using Diagnosis.Domain.CareTeam;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

internal sealed class CareTeamMemberConfiguration : IEntityTypeConfiguration<CareTeamMember>
{
    public void Configure(EntityTypeBuilder<CareTeamMember> b)
    {
        b.ToTable("student_care_team_members");
        b.HasKey(m => m.Id);
        b.Property(m => m.Id).ValueGeneratedNever();
        b.Property(m => m.Version).IsRowVersion();

        // On the care team once at a time, also when two Supervisors add the same person at the same moment.
        b.HasIndex(m => new { m.StudentId, m.UserId }).IsUnique().HasFilter("\"RemovedAt\" IS NULL").HasDatabaseName("IX_student_care_team_members_one_active");
        b.HasIndex(m => m.UserId).HasFilter("\"RemovedAt\" IS NULL");
    }
}
