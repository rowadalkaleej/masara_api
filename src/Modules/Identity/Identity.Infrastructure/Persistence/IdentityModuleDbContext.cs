using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence;

/// <summary>
/// The Identity module's only DbContext. It owns the <c>identity</c> schema and nothing else; other modules
/// never read these tables (they go through <c>Identity.Contracts</c>). It derives from
/// <see cref="IdentityUserContext{TUser, TKey}"/>: ASP.NET Core Identity's user, claim, login and token
/// tables, and no Identity roles tables (roles are Masara's own, scoped, from B2). The shared outbox and
/// audit tables are mapped so this context can write to them in the same transaction, but are excluded from
/// its migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class IdentityModuleDbContext(DbContextOptions<IdentityModuleDbContext> options)
    : IdentityUserContext<ApplicationUser, Guid>(options)
{
    public const string Schema = "identity";

    public DbSet<ErasedAccount> ErasedAccounts => Set<ErasedAccount>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<SecurityEvent> SecurityEvents => Set<SecurityEvent>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<SystemRoleDefaultGrant> SystemRoleDefaultGrants => Set<SystemRoleDefaultGrant>();
    public DbSet<UserRoleAssignment> Assignments => Set<UserRoleAssignment>();
    public DbSet<SupervisorAppointment> SupervisorAppointments => Set<SupervisorAppointment>();
    public DbSet<SupervisorAppointmentDecline> SupervisorAppointmentDeclines => Set<SupervisorAppointmentDecline>();
    public DbSet<BuildingBlocks.Auditing.AuditLog> AuditLogs => Set<BuildingBlocks.Auditing.AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Identity's own mappings first, so the configurations below can rename and extend them.
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityModuleDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
