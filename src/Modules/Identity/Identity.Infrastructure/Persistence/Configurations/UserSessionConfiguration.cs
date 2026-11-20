using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

internal sealed class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("user_sessions", t => t.HasCheckConstraint(
            "ck_user_sessions_revoke_reason",
            "\"RevokeReason\" IS NULL OR \"RevokeReason\" IN ("
            + string.Join(", ", Enum.GetNames<SessionRevokeReason>().Select(n => $"'{n}'")) + ")"));

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.RefreshTokenHash).IsRequired();
        builder.Property(s => s.SecurityStamp).IsRequired();
        builder.Property(s => s.IpAddress).HasColumnType("inet");
        builder.Property(s => s.UserAgent).HasMaxLength(UserSession.UserAgentMaxLength);
        builder.Property(s => s.RevokeReason).HasConversion<string>();
        builder.Ignore(s => s.IsRevoked);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => s.RefreshTokenHash).IsUnique();
        builder.HasIndex(s => s.PreviousTokenHash);
        builder.HasIndex(s => new { s.UserId, s.RevokedAt });
        builder.HasIndex(s => s.FamilyId);
        builder.HasIndex(s => s.AbsoluteExpiresAt);
    }
}
