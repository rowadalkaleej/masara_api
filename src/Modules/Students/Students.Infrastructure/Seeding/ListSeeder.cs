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

    internal sealed record Band(string Code, string NameAr, string NameEn, decimal MinPercent, decimal Points = 0);

    /// <summary>The four levels printed on the term result notice (layout C) with their bands.</summary>
    public static IReadOnlyList<Band> MasteryLevels { get; } =
    [
        new("outstanding", "متفوق", "Outstanding", 95),
        new("advanced", "متقدم", "Advanced", 85),
        new("proficient", "متمكن", "Proficient", 75),
        new("not_passed", "غير مجتاز", "Not passed", 0),
    ];

    /// <summary>The certificate's general grades by year average, with the points of layout A.</summary>
    public static IReadOnlyList<Band> GeneralGrades { get; } =
    [
        new("excellent", "ممتاز", "Excellent", 90, 4),
        new("very_good", "جيد جداً", "Very good", 80, 3),
        new("good", "جيد", "Good", 70, 2),
        new("acceptable", "مقبول", "Acceptable", 60, 1),
        new("weak", "ضعيف", "Weak", 0, 0),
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

        HashSet<string> mastery = [.. await db.MasteryLevels.Select(n => n.Code).ToListAsync(ct)];
        sequence = 0;
        foreach (Band b in MasteryLevels)
        {
            sequence++;
            if (!mastery.Contains(b.Code))
            {
                db.MasteryLevels.Add(new MasteryLevel { Id = Guid.CreateVersion7(), Code = b.Code, NameAr = b.NameAr, NameEn = b.NameEn, MinPercent = b.MinPercent, Sequence = sequence });
            }
        }

        HashSet<string> general = [.. await db.GeneralGrades.Select(n => n.Code).ToListAsync(ct)];
        sequence = 0;
        foreach (Band b in GeneralGrades)
        {
            sequence++;
            if (!general.Contains(b.Code))
            {
                db.GeneralGrades.Add(new GeneralGrade
                {
                    Id = Guid.CreateVersion7(), Code = b.Code, NameAr = b.NameAr, NameEn = b.NameEn, MinPercent = b.MinPercent, Points = b.Points, Sequence = sequence,
                });
            }
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
