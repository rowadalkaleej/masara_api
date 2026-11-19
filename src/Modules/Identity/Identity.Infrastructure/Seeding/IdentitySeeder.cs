using Identity.Domain.Users;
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
/// without both values; other environments log a warning and skip. The administrator's Platform
/// assignment is added with roles in B2.
/// </summary>
internal sealed partial class IdentitySeeder(
    IdentityModuleDbContext db,
    UserManager<ApplicationUser> users,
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
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, ct))
        {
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

        LogSeeded(logger);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform administrator not seeded: {EmailKey} and {PasswordKey} are not set.")]
    private static partial void LogSkipped(ILogger logger, string emailKey, string passwordKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded the platform administrator.")]
    private static partial void LogSeeded(ILogger logger);
}
