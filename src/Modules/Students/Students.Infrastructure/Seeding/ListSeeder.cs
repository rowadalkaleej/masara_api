using Microsoft.EntityFrameworkCore;
using Students.Domain.Lists;
using Students.Infrastructure.Persistence;

namespace Students.Infrastructure.Seeding;

/// <summary>Adds the countries and education levels that are missing (by code) on every start; rows staff changed
/// are left as they are.</summary>
internal static class ListSeeder
{
    internal sealed record Level(string Code, string NameAr, string NameEn);

    /// <summary>From the social research form (المستوى التعليمي).</summary>
    public static IReadOnlyList<Level> EducationLevels { get; } =
    [
        new("illiterate", "أمي", "Illiterate"),
        new("literate", "يقرأ ويكتب", "Reads and writes"),
        new("primary", "ابتدائي", "Primary"),
        new("intermediate", "متوسط", "Intermediate"),
        new("secondary", "ثانوي", "Secondary"),
        new("diploma", "دبلوم", "Diploma"),
        new("bachelor", "جامعي", "Bachelor's degree"),
        new("postgraduate", "دراسات عليا", "Postgraduate"),
    ];

    public static async Task SeedAsync(StudentsDbContext db, CancellationToken ct)
    {
        HashSet<string> countries = [.. await db.Nationalities.Select(n => n.Code).ToListAsync(ct)];
        int sequence = 0;
        foreach (CountrySeed.Country c in CountrySeed.All)
        {
            sequence++;
            if (!countries.Contains(c.Code))
            {
                db.Nationalities.Add(new Nationality { Id = Guid.CreateVersion7(), Code = c.Code, NameAr = c.NameAr, NameEn = c.NameEn, Sequence = sequence });
            }
        }

        HashSet<string> levels = [.. await db.EducationLevels.Select(n => n.Code).ToListAsync(ct)];
        sequence = 0;
        foreach (Level l in EducationLevels)
        {
            sequence++;
            if (!levels.Contains(l.Code))
            {
                db.EducationLevels.Add(new EducationLevel { Id = Guid.CreateVersion7(), Code = l.Code, NameAr = l.NameAr, NameEn = l.NameEn, Sequence = sequence });
            }
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
