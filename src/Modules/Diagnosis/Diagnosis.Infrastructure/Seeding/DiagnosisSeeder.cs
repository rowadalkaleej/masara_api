using Catalog.Contracts;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Diagnosis.Infrastructure.Seeding;

/// <summary>
/// The starter catalogue (plan A9, R9), when <c>Seed:CatalogStarter</c> is true, after the Catalog starter seed
/// (whose <c>EV-…</c> skills the metrics link to). Every item is written once and marked in
/// <c>diagnosis.seed_markers</c>, so an item the administrators deleted or changed is never brought back, and an
/// existing database gets only what it has not had. A code that already exists (moved from Catalog, A2) is kept.
/// </summary>
internal static class DiagnosisSeeder
{
    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        if (!bool.TryParse(services.GetRequiredService<IConfiguration>()["Seed:CatalogStarter"], out bool enabled) || !enabled)
        {
            return;
        }

        DiagnosisDbContext db = services.GetRequiredService<DiagnosisDbContext>();
        DateTimeOffset now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        HashSet<string> done = [.. await db.SeedMarkers.Select(m => m.Key).ToListAsync(ct)];

        await SeedCategoriesAsync(db, done, now, ct);
        await SeedDiagnosesAsync(db, done, now, ct);
        await SeedListsAsync(db, done, now, ct);
        await SeedMetricsAsync(db, services.GetRequiredService<ICatalogReader>(), done, now, ct);
    }

    private static void Mark(DiagnosisDbContext db, HashSet<string> done, string key, DateTimeOffset now)
    {
        done.Add(key);
        db.SeedMarkers.Add(new SeedMarker { Key = key, AppliedAt = now });
    }

    private static async Task SeedCategoriesAsync(DiagnosisDbContext db, HashSet<string> done, DateTimeOffset now, CancellationToken ct)
    {
        HashSet<string> existing = [.. await db.Categories.Select(c => c.Code).ToListAsync(ct)];
        int sequence = await db.Categories.Where(c => c.ParentId == null).CountAsync(ct);
        foreach (DiagnosisStarterData.Category c in DiagnosisStarterData.Categories)
        {
            string key = $"category:{c.Code}";
            if (done.Contains(key))
            {
                continue;
            }

            if (!existing.Contains(c.Code))
            {
                var category = DiagnosisCategory.Create(null, c.Code, now);
                category.Set(c.Ar, c.En, null, null, null, ++sequence);
                db.Categories.Add(category);
            }

            Mark(db, done, key, now);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedDiagnosesAsync(DiagnosisDbContext db, HashSet<string> done, DateTimeOffset now, CancellationToken ct)
    {
        Dictionary<string, Guid> categories = await db.Categories.ToDictionaryAsync(c => c.Code, c => c.Id, ct);
        HashSet<string> existing = [.. await db.Diagnoses.Select(d => d.Code).ToListAsync(ct)];
        int sequence = await db.Diagnoses.CountAsync(ct);
        foreach (DiagnosisStarterData.Dx d in DiagnosisStarterData.Diagnoses)
        {
            string key = $"diagnosis:{d.Code}";
            if (done.Contains(key))
            {
                continue;
            }

            if (!existing.Contains(d.Code) && categories.TryGetValue(d.Category, out Guid categoryId))
            {
                var diagnosis = DiagnosisDefinition.Create(null, d.Code, now, d.Active);
                diagnosis.Set(categoryId, d.Ar, d.En, null, null, d.Formal, d.Composite, d.Codes, d.Subtypes, d.Scales, d.Fields);
                diagnosis.SetSequence(++sequence);
                db.Diagnoses.Add(diagnosis);
            }

            Mark(db, done, key, now);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedListsAsync(DiagnosisDbContext db, HashSet<string> done, DateTimeOffset now, CancellationToken ct)
    {
        HashSet<string> noor = [.. await db.NoorCategories.Select(n => n.Code).ToListAsync(ct)];
        int sequence = noor.Count;
        foreach ((string code, string ar, string en) in DiagnosisStarterData.NoorCategories)
        {
            if (done.Contains($"noor:{code}"))
            {
                continue;
            }

            if (!noor.Contains(code))
            {
                db.NoorCategories.Add(NoorCategory.Create(code, ar, en, ++sequence));
            }

            Mark(db, done, $"noor:{code}", now);
        }

        HashSet<string> instruments = [.. await db.Instruments.Select(i => i.Code).ToListAsync(ct)];
        sequence = instruments.Count;
        foreach ((string code, string ar, string en) in DiagnosisStarterData.Instruments)
        {
            if (done.Contains($"instrument:{code}"))
            {
                continue;
            }

            if (!instruments.Contains(code))
            {
                db.Instruments.Add(AssessmentInstrument.Create(code, ar, en, ++sequence));
            }

            Mark(db, done, $"instrument:{code}", now);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedMetricsAsync(DiagnosisDbContext db, ICatalogReader catalog, HashSet<string> done, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyDictionary<string, Guid> skills = await catalog.GetSkillIdsByCodeAsync(DiagnosisStarterData.SkillCodes, ct);
        IReadOnlyDictionary<string, Guid> scales = await catalog.GetScaleIdsByCodeAsync(["WMG-3", "ACH-5", "IND-3", "BIN", "DEF-3"], ct);
        var headingCodes = (await catalog.GetSkillCategoriesAsync(null, ct)).ToDictionary(c => c.Id, c => c.Code);
        var skillHeadings = (await catalog.GetSkillsAsync(skills.Values, ct))
            .ToDictionary(s => s.Code, s => headingCodes.GetValueOrDefault(s.CategoryId, string.Empty));
        Dictionary<string, Guid> diagnoses = await db.Diagnoses.ToDictionaryAsync(d => d.Code, d => d.Id, ct);
        var existing = (await db.Metrics.Select(m => new { m.DiagnosisId, m.SkillId }).ToListAsync(ct)).Select(m => (m.DiagnosisId, m.SkillId)).ToHashSet();
        var sequences = (await db.Metrics.GroupBy(m => m.DiagnosisId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(g => g.Key ?? Guid.Empty, g => g.Count); // Guid.Empty = the shared core

        foreach (DiagnosisStarterData.Metric m in DiagnosisStarterData.Metrics(skillHeadings))
        {
            string key = $"metric:{m.Diagnosis ?? "CORE"}:{m.Skill}";
            Guid? diagnosisId = m.Diagnosis is null ? null : diagnoses.GetValueOrDefault(m.Diagnosis);
            // A skill or scale the Catalog does not have (starter seed off there, or deleted) is left for later.
            if (done.Contains(key) || !skills.TryGetValue(m.Skill, out Guid skillId) || m.Scale is not null && !scales.ContainsKey(m.Scale)
                || m.Diagnosis is not null && diagnosisId == Guid.Empty)
            {
                continue;
            }

            if (existing.Add((diagnosisId, skillId)))
            {
                int sequence = sequences.GetValueOrDefault(diagnosisId ?? Guid.Empty) + 1;
                sequences[diagnosisId ?? Guid.Empty] = sequence;
                var metric = DiagnosisMetric.Create(diagnosisId, skillId);
                metric.Set(m.Scale is null ? null : scales[m.Scale], m.Discipline, null, m.Respondent, false, null, m.HigherIsBetter, sequence);
                db.Metrics.Add(metric);
            }

            Mark(db, done, key, now);
        }

        await db.SaveChangesAsync(ct);
    }
}
