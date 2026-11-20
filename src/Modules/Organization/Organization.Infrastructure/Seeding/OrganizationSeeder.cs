using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Organization.Domain.Branches;
using Organization.Domain.Companies;
using Organization.Infrastructure.Persistence;

namespace Organization.Infrastructure.Seeding;

/// <summary>
/// The single company of release 1, from <c>Organization:Company</c> (code, Arabic and English names), on
/// first start. In Development (and tests) also three demo branches. Idempotent by code.
/// </summary>
internal sealed class OrganizationSeeder(
    OrganizationDbContext db,
    IConfiguration cfg,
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
        DateTimeOffset now = clock.GetUtcNow();
        Company? company = await db.Companies.OrderBy(c => c.CreatedAt).FirstOrDefaultAsync(ct);
        if (company is null)
        {
            company = Company.Create(
                cfg["Organization:Company:Code"] ?? "RAIS",
                cfg["Organization:Company:NameAr"] ?? "مدارس رواد الخليج",
                cfg["Organization:Company:NameEn"] ?? "Rowad Alkhaleej Schools",
                now);
            db.Companies.Add(company);
        }

        if (env.IsDevelopment())
        {
            List<string> existing = await db.Branches.Select(b => b.Code).ToListAsync(ct);
            foreach ((string code, string nameAr, string nameEn, string city) in DemoBranches)
            {
                if (!existing.Contains(code))
                {
                    db.Branches.Add(Branch.Create(company.Id, code, nameAr, nameEn, city, now));
                }
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
