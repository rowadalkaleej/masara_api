using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.Users;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Seeding;

/// <summary>
/// Creates the Platform Administrator from <c>MASARA_SEED_ADMIN_EMAIL</c> and
/// <c>MASARA_SEED_ADMIN_PASSWORD</c> (environment variables or any configuration source). Idempotent: an
/// existing account with that email is left untouched, password included. Production refuses to start
/// without both values; other environments log a warning and skip.
///
/// <para>Before that, the six system roles: created when missing; roles whose defaults are "everything at
/// their level" (Platform and Company Administrator) gain new catalog codes; every system role loses codes no
/// longer in the catalog. Other roles' permissions are left to administrators. The administrator holds
/// Platform Administrator at Platform scope.</para>
/// </summary>
internal sealed partial class IdentitySeeder(
    IdentityModuleDbContext db,
    UserManager<ApplicationUser> users,
    PermissionCatalog catalog,
    DemoUserSeeder demo,
    IConfiguration cfg,
    IHostEnvironment env,
    TimeProvider clock,
    ILogger<IdentitySeeder> logger)
{
    public const string AdminEmailKey = "MASARA_SEED_ADMIN_EMAIL";
    public const string AdminPasswordKey = "MASARA_SEED_ADMIN_PASSWORD";
    public const string AdminFullName = "Platform Administrator";

    public async Task SeedAsync(CancellationToken ct)
    {
        Role platformAdmin = await SeedSystemRolesAsync(ct);
        await SeedAdministratorAsync(platformAdmin, ct);
        if (env.IsDevelopment())
        {
            await demo.SeedAsync(ct);
        }
    }

    private async Task<Role> SeedSystemRolesAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        List<Role> existing = await db.Roles.Include(r => r.Permissions).Where(r => r.IsSystem).ToListAsync(ct);
        foreach (SystemRoles.Definition definition in SystemRoles.All)
        {
            Role? role = existing.SingleOrDefault(r => r.SystemKey == definition.Key);
            if (role is null)
            {
                role = Role.CreateSystem(definition.Key, definition.NameAr, definition.NameEn, definition.Level, now);
                role.ReplacePermissions(definition.Defaults ?? catalog.CodesAllowedAt(definition.Level));
                db.Roles.Add(role);
                existing.Add(role);
                continue;
            }

            IEnumerable<string> kept = role.PermissionCodes.Where(catalog.Contains);
            role.ReplacePermissions(definition.Defaults is null ? kept.Union(catalog.CodesAllowedAt(definition.Level)) : kept);
        }

        await db.SaveChangesAsync(ct);
        return existing.Single(r => r.SystemKey == SystemRoleKeys.PlatformAdministrator);
    }

    private async Task SeedAdministratorAsync(Role platformAdmin, CancellationToken ct)
    {
        string? email = cfg[AdminEmailKey];
        string? password = cfg[AdminPasswordKey];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            if (env.IsProduction())
            {
                throw new InvalidOperationException(
                    $"{AdminEmailKey} and {AdminPasswordKey} must be set in Production to seed the platform administrator.");
            }

            LogSkipped(logger, AdminEmailKey, AdminPasswordKey);
            return;
        }

        string normalized = ApplicationUser.NormalizeEmail(email);
        if (await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, ct) is { } existing)
        {
            await EnsurePlatformAssignmentAsync(existing.Id, platformAdmin.Id, ct);
            return;
        }

        var admin = ApplicationUser.Create(email, AdminFullName, createdBy: null, clock.GetUtcNow());
        admin.EmailConfirmed = true;
        IdentityResult created = await users.CreateAsync(admin, password);
        if (!created.Succeeded)
        {
            // Codes only (PasswordTooShort, ...): never the password.
            throw new InvalidOperationException(
                "The seeded platform administrator could not be created: "
                + string.Join(", ", created.Errors.Select(e => e.Code)));
        }

        await EnsurePlatformAssignmentAsync(admin.Id, platformAdmin.Id, ct);
        LogSeeded(logger);
    }

    private async Task EnsurePlatformAssignmentAsync(Guid userId, Guid roleId, CancellationToken ct)
    {
        if (!await db.Assignments.AnyAsync(a => a.UserId == userId && a.RoleId == roleId && a.ScopeType == ScopeType.Platform, ct))
        {
            db.Assignments.Add(UserRoleAssignment.Create(userId, roleId, ScopeType.Platform, null, null, clock.GetUtcNow()));
            await db.SaveChangesAsync(ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform administrator not seeded: {EmailKey} and {PasswordKey} are not set.")]
    private static partial void LogSkipped(ILogger logger, string emailKey, string passwordKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded the platform administrator.")]
    private static partial void LogSeeded(ILogger logger);
}
