using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Diagnosis.Infrastructure.Seeding;

/// <summary>
/// Seeds the starter categories and diagnoses (database.md §4) when <c>Seed:DiagnosisStarter</c> is true. Every item
/// is written once and marked in <c>diagnosis.seed_markers</c>, so an item the supervisor deleted or changed is never
/// brought back; an existing code is kept as it is.
/// </summary>
internal static class DiagnosisSeeder
{
    public const string Flag = "Seed:DiagnosisStarter";

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        if (!bool.TryParse(services.GetRequiredService<IConfiguration>()[Flag], out bool enabled) || !enabled)
        {
            return;
        }

        DiagnosisDbContext db = services.GetRequiredService<DiagnosisDbContext>();
        DateTimeOffset now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        HashSet<string> done = [.. await db.SeedMarkers.Select(m => m.Key).ToListAsync(ct)];

        Dictionary<string, DiagnosisCategory> categories = await db.Categories.Where(c => c.ParentId == null).ToDictionaryAsync(c => c.Code, ct);
        int sequence = categories.Count == 0 ? 0 : categories.Values.Max(c => c.Sequence);
        foreach (DiagnosisStarterData.Category c in DiagnosisStarterData.Categories)
        {
            string key = $"v2-category:{c.Code}";
            if (done.Contains(key))
            {
                continue;
            }

            if (!categories.ContainsKey(c.Code) && !await db.Categories.AnyAsync(x => x.Code == c.Code, ct))
            {
                DiagnosisCategory created = DiagnosisCategory.Create(null, c.Code, c.Ar, c.En, null, null, null, ++sequence, now, null).Value!;
                db.Categories.Add(created);
                categories[c.Code] = created;
            }

            Mark(db, done, key, now);
        }

        await db.SaveChangesAsync(ct);

        HashSet<string> existing = [.. await db.Diagnoses.Select(d => d.Code).ToListAsync(ct)];
        Dictionary<Guid, int> perCategory = [];
        foreach (DiagnosisStarterData.Dx d in DiagnosisStarterData.Diagnoses)
        {
            string key = $"v2-diagnosis:{d.Code}";
            if (done.Contains(key))
            {
                continue;
            }

            if (!existing.Contains(d.Code) && categories.TryGetValue(d.Category, out DiagnosisCategory? category))
            {
                if (!perCategory.TryGetValue(category.Id, out int next))
                {
                    next = await db.Diagnoses.Where(x => x.CategoryId == category.Id).MaxAsync(x => (int?)x.Sequence, ct) ?? 0;
                }

                perCategory[category.Id] = ++next;
                var diagnosis = DiagnosisDefinition.Create(
                    null, d.Code, category.Id, new DiagnosisText(d.Ar, d.En, null, null, d.Code, d.Nature, null, null), next, now, null);
                List<ClassificationInput> inputs =
                [
                    .. d.Codes.Select(code => new ClassificationInput(
                        null, Enum.Parse<ClassificationSystem>(code.System), code.SystemOther, code.StandardCode, null,
                        code.LabelEn is null ? d.En : $"{d.En}, {code.LabelEn}", null, null)),
                ];
                Queue<string> codes = new();
                foreach (ClassificationInput _ in inputs)
                {
                    codes.Enqueue(await db.NextClassificationCodeAsync(ct));
                }

                diagnosis.SetClassifications(inputs, codes.Dequeue);
                db.Diagnoses.Add(diagnosis);
                existing.Add(d.Code);
            }

            Mark(db, done, key, now);
        }

        await db.SaveChangesAsync(ct);
    }

    private static void Mark(DiagnosisDbContext db, HashSet<string> done, string key, DateTimeOffset now)
    {
        db.SeedMarkers.Add(new SeedMarker { Key = key, AppliedAt = now });
        done.Add(key);
    }
}
