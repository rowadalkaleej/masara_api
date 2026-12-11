using Catalog.Contracts;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Diagnosis.Infrastructure.Seeding;

/// <summary>
/// The default disciplines, evaluation types, 0–10 rating and domain disciplines (revision-2.md), always; and the
/// starter catalogue (plan A9, R9) when <c>Seed:CatalogStarter</c> is true, after the Catalog starter seed (whose
/// <c>EVS-…</c> skills the metrics link to). Every item is written once and marked in
/// <c>diagnosis.seed_markers</c>, so an item the administrators deleted or changed is never brought back, and an
/// existing database gets only what it has not had. A code that already exists (moved from Catalog, A2) is kept.
/// </summary>
internal static class DiagnosisSeeder
{
    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        DiagnosisDbContext db = services.GetRequiredService<DiagnosisDbContext>();
        DateTimeOffset now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        HashSet<string> done = [.. await db.SeedMarkers.Select(m => m.Key).ToListAsync(ct)];
        ICatalogReader catalog = services.GetRequiredService<ICatalogReader>();

        // The defaults the evaluation needs (revision-2.md C1, C3) are always seeded; administrators edit them later.
        await SeedLookupsAsync(db, done, now, ct);
        await SeedDomainDisciplinesAsync(db, catalog, done, now, ct);

        if (!bool.TryParse(services.GetRequiredService<IConfiguration>()["Seed:CatalogStarter"], out bool enabled) || !enabled)
        {
            return;
        }

        await SeedCategoriesAsync(db, done, now, ct);
        await SeedDiagnosesAsync(db, done, now, ct);
        await SeedListsAsync(db, done, now, ct);
        await SeedMetricsAsync(db, catalog, done, now, ct);
    }

    private static async Task SeedLookupsAsync(DiagnosisDbContext db, HashSet<string> done, DateTimeOffset now, CancellationToken ct)
    {
        HashSet<string> disciplines = [.. await db.Disciplines.Select(d => d.Code).ToListAsync(ct)];
        int sequence = disciplines.Count;
        foreach (DiagnosisStarterData.DisciplineSeed d in DiagnosisStarterData.Disciplines)
        {
            string key = $"discipline:{d.Code}";
            if (done.Contains(key))
            {
                continue;
            }

            if (!disciplines.Contains(d.Code))
            {
                var discipline = Discipline.Create(null, d.Code, now);
                discipline.Set(d.Ar, d.En, d.NeedsSubject, null, ++sequence);
                db.Disciplines.Add(discipline);
            }

            Mark(db, done, key, now);
        }

        List<EvaluationType> types = await db.EvaluationTypes.ToListAsync(ct);
        sequence = types.Count;
        foreach ((string code, EvaluationPurpose purpose, string ar, string en) in DiagnosisStarterData.EvaluationTypes)
        {
            string key = $"evaluation-type:{code}";
            if (done.Contains(key))
            {
                continue;
            }

            // At most one active type per purpose Initial / Review: an existing one is kept.
            if (types.All(t => t.Code != code) && (purpose == EvaluationPurpose.Other || types.All(t => t.Purpose != purpose || !t.IsActive)))
            {
                var type = EvaluationType.Create(null, code, purpose, now);
                type.Set(ar, en, ++sequence);
                db.EvaluationTypes.Add(type);
                types.Add(type);
            }

            Mark(db, done, key, now);
        }

        if (!done.Contains("rating"))
        {
            HashSet<int> values = [.. await db.RatingLevels.Select(r => r.Value).ToListAsync(ct)];
            foreach ((int value, string ar, string en) in DiagnosisStarterData.RatingLevels.Where(r => !values.Contains(r.Value)))
            {
                db.RatingLevels.Add(RatingLevel.Create(value, ar, en));
            }

            if (!await db.RatingSettings.AnyAsync(ct))
            {
                db.RatingSettings.Add(RatingSettings.Create(RatingSettings.DefaultWeakBelow, now));
            }

            Mark(db, done, "rating", now);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedDomainDisciplinesAsync(DiagnosisDbContext db, ICatalogReader catalog, HashSet<string> done, DateTimeOffset now, CancellationToken ct)
    {
        var domains = (await catalog.GetDomainsAsync(ct)).ToDictionary(d => d.Code, d => d.Id);
        Dictionary<string, Guid> disciplines = await db.Disciplines.ToDictionaryAsync(d => d.Code, d => d.Id, ct);
        HashSet<Guid> existing = [.. await db.DomainDisciplines.Select(d => d.DomainId).ToListAsync(ct)];
        foreach ((string domain, string discipline) in DiagnosisStarterData.DomainDisciplines)
        {
            string key = $"domain-discipline:{domain}";
            // A domain the Catalog does not have yet (its starter seed off) is left for a later start.
            if (done.Contains(key) || !domains.TryGetValue(domain, out Guid domainId))
            {
                continue;
            }

            if (existing.Add(domainId) && disciplines.TryGetValue(discipline, out Guid disciplineId))
            {
                db.DomainDisciplines.Add(DomainDiscipline.Create(domainId, disciplineId));
            }

            Mark(db, done, key, now);
        }

        await db.SaveChangesAsync(ct);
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
        IReadOnlyDictionary<string, Guid> skillIds = await catalog.GetSkillIdsByCodeAsync(DiagnosisStarterData.SkillCodes, ct);
        var skillDomains = (await catalog.GetSkillsAsync(skillIds.Values, ct)).ToDictionary(s => s.Code, s => s.DomainId);
        Dictionary<Guid, Guid> domainDisciplines = await db.DomainDisciplines.ToDictionaryAsync(d => d.DomainId, d => d.DisciplineId, ct);
        Dictionary<Guid, Discipline> disciplines = await db.Disciplines.ToDictionaryAsync(d => d.Id, ct);
        Dictionary<string, Guid> diagnoses = await db.Diagnoses.ToDictionaryAsync(d => d.Code, d => d.Id, ct);
        var existing = (await db.Metrics.Select(m => new { m.DiagnosisId, m.SkillId }).ToListAsync(ct)).Select(m => (m.DiagnosisId, m.SkillId)).ToHashSet();
        var sequences = (await db.Metrics.GroupBy(m => m.DiagnosisId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(g => g.Key ?? Guid.Empty, g => g.Count); // Guid.Empty = the shared core

        foreach (DiagnosisStarterData.Metric m in DiagnosisStarterData.Metrics)
        {
            string key = $"metric:{m.Diagnosis ?? "CORE"}:{m.Skill}";
            Guid? diagnosisId = m.Diagnosis is null ? null : diagnoses.GetValueOrDefault(m.Diagnosis);
            // A skill the Catalog does not have (starter seed off there, or deleted), or a domain without a default
            // discipline, is left for later.
            if (done.Contains(key) || !skillIds.TryGetValue(m.Skill, out Guid skillId) || m.Diagnosis is not null && diagnosisId == Guid.Empty
                || skillDomains.GetValueOrDefault(m.Skill) is not { } domainId || !domainDisciplines.TryGetValue(domainId, out Guid disciplineId))
            {
                continue;
            }

            if (existing.Add((diagnosisId, skillId)))
            {
                int sequence = sequences.GetValueOrDefault(diagnosisId ?? Guid.Empty) + 1;
                sequences[diagnosisId ?? Guid.Empty] = sequence;
                var metric = DiagnosisMetric.Create(diagnosisId, skillId);
                metric.Set(m.Unit, disciplineId, disciplines[disciplineId].NeedsSubject, null, m.Respondent, false, m.Threshold, m.HigherIsBetter, sequence);
                db.Metrics.Add(metric);
            }

            Mark(db, done, key, now);
        }

        await db.SaveChangesAsync(ct);
    }
}
