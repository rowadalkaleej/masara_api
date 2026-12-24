using Diagnosis.Domain.Referrals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

// Students and users live in other modules: referenced by id, checked in code.

internal sealed class ReferralConfiguration : IEntityTypeConfiguration<Referral>
{
    public void Configure(EntityTypeBuilder<Referral> b)
    {
        b.ToTable("referrals");
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Report).HasMaxLength(Referral.ReportMaxLength);
        b.Property(r => r.State).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.DeclineReason).HasMaxLength(Referral.ReasonMaxLength);
        b.Property(r => r.Version).IsRowVersion();
        b.HasIndex(r => new { r.State, r.SentAt });
        b.HasIndex(r => new { r.StudentId, r.SentAt });
        b.HasIndex(r => new { r.SentBy, r.SentAt });
    }
}