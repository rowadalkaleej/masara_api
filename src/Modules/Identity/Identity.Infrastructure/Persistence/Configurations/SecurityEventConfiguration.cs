using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

internal sealed class SecurityEventConfiguration : IEntityTypeConfiguration<SecurityEvent>
{
    public void Configure(EntityTypeBuilder<SecurityEvent> builder)
    {
        builder.ToTable("security_events", t => t.HasCheckConstraint(
            "ck_security_events_type",
            "\"Type\" IN (" + string.Join(", ", Enum.GetNames<SecurityEventType>().Select(n => $"'{n}'")) + ")"));

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Type).HasConversion<string>().IsRequired();
        builder.Property(e => e.TargetEmail).HasMaxLength(ApplicationUser.EmailMaxLength);
        builder.Property(e => e.ScopeType).HasMaxLength(16);
        builder.Property(e => e.IpAddress).HasColumnType("inet");
        builder.Property(e => e.UserAgent).HasMaxLength(UserSession.UserAgentMaxLength);
        builder.Property(e => e.Details).HasColumnType("jsonb");

        // No foreign keys: history stays writable for any id (unknown accounts, later-removed rows).
        builder.HasIndex(e => e.OccurredAt).IsDescending();
        builder.HasIndex(e => new { e.TargetUserId, e.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(e => new { e.ActorUserId, e.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(e => new { e.Type, e.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(e => new { e.ScopeType, e.ScopeId, e.OccurredAt }).IsDescending(false, false, true);
    }
}
