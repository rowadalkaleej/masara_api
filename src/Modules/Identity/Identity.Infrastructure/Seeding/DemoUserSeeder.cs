using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Organization.Contracts.Directory;

namespace Identity.Infrastructure.Seeding;

/// <summary>
/// The demo users, Development and tests only, and only when <c>MASARA_SEED_DEMO_PASSWORD</c> is set (no password is
/// committed). The BRD's example users (§4.5): Ahmed, organization administrator; Sara, branch manager in Riyadh and
/// teacher in Jeddah; Mohamed, specialist in Riyadh and Dammam. Not from the BRD: Hessa, Supervisor in Riyadh, because
/// none of the others can open the branch scheduling settings. Idempotent by email.
/// </summary>
internal sealed class DemoUserSeeder(
    IdentityModuleDbContext db,
    UserManager<ApplicationUser> users,
    IBranchDirectory branches,
    IConfiguration cfg,
    TimeProvider clock)
{
    public const string PasswordKey = "MASARA_SEED_DEMO_PASSWORD";

    internal sealed record DemoUser(string Email, string FullName, (string RoleKey, string? BranchCode)[] Roles);

    public static readonly DemoUser[] Users =
    [
        new("ahmed@demo.masara.local", "Ahmed Al-Harbi", [(SystemRoleKeys.OrganizationAdministrator, null)]),
        new("sara@demo.masara.local", "Sara Al-Qahtani", [(SystemRoleKeys.BranchManager, "RUH"), (SystemRoleKeys.Teacher, "JED")]),
        new("mohamed@demo.masara.local", "Mohamed Al-Otaibi", [(SystemRoleKeys.Specialist, "RUH"), (SystemRoleKeys.Specialist, "DMM")]),
        new("hessa@demo.masara.local", "Hessa Al-Mutairi", [(SystemRoleKeys.SpecialEducationSupervisor, "RUH")]),
    ];

    public async Task SeedAsync(CancellationToken ct)
    {
        string? password = cfg[PasswordKey];
        if (string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        var branchIds = (await branches.GetAllAsync(ct)).ToDictionary(b => b.Code, b => b.Id);
        Dictionary<string, Guid> roleIds = await db.Roles.Where(r => r.SystemKey != null).ToDictionaryAsync(r => r.SystemKey!, r => r.Id, ct);
        DateTimeOffset now = clock.GetUtcNow();

        foreach (DemoUser demoUser in Users)
        {
            string normalized = ApplicationUser.NormalizeEmail(demoUser.Email);
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, ct))
            {
                continue;
            }

            var user = ApplicationUser.Create(demoUser.Email, demoUser.FullName, createdBy: null, now);
            user.EmailConfirmed = true;
            IdentityResult created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                throw new InvalidOperationException(
                    "A demo user could not be created: " + string.Join(", ", created.Errors.Select(e => e.Code)));
            }

            foreach ((string roleKey, string? branchCode) in demoUser.Roles)
            {
                if (branchCode is not null && !branchIds.ContainsKey(branchCode))
                {
                    continue;
                }

                (ScopeType scopeType, Guid? scopeId) = branchCode is null
                    ? (ScopeType.Platform, (Guid?)null)
                    : (ScopeType.Branch, branchIds[branchCode]);
                db.Assignments.Add(UserRoleAssignment.Create(user.Id, roleIds[roleKey], scopeType, scopeId, null, now));
            }

            await db.SaveChangesAsync(ct);
        }
    }
}
