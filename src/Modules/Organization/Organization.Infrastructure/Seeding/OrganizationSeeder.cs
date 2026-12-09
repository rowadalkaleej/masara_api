using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Organization.Domain.Branches;
using Organization.Infrastructure.Persistence;

namespace Organization.Infrastructure.Seeding;

/// <summary>
/// In Development (and tests) three demo branches. Idempotent by code. The organization itself has no record
/// (one organization owns every branch).
/// </summary>
internal sealed class OrganizationSeeder(
    OrganizationDbContext db,
    IHostEnvironment env,
    TimeProvider clock)
{
    internal static readonly (string Code, string NameAr, string NameEn, string City)[] DemoBranches =
    [
        ("RUH", "فرع الرياض", "Riyadh Branch", "Riyadh"),
        ("JED", "فرع جدة", "Jeddah Branch", "Jeddah"),
        ("DMM", "فرع الدمام", "Dammam Branch", "Dammam"),
    ];

    public async Task SeedAsync(CancellationToken ct)
    {
        if (!env.IsDevelopment())
        {
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        List<string> existing = await db.Branches.Select(b => b.Code).ToListAsync(ct);
        foreach ((string code, string nameAr, string nameEn, string city) in DemoBranches)
        {
            if (!existing.Contains(code))
            {
                db.Branches.Add(Branch.Create(code, nameAr, nameEn, city, now));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
