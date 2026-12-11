using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Diagnosis.Application.Features.Lookups;
using Diagnosis.Contracts.Metrics;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Metrics;

/// <summary>The metrics of a diagnosis or the core metrics, resolved against the Catalog (plan A3).</summary>
internal sealed class MetricReads(DiagnosisDbContext db, ICatalogReader catalog, LookupReads lookups)
{
    public async Task<IReadOnlyList<MetricItem>> ListAsync(Guid? diagnosisId, CancellationToken ct)
    {
        List<DiagnosisMetric> metrics = await db.Metrics.AsNoTracking().Where(m => m.DiagnosisId == diagnosisId).OrderBy(m => m.Sequence).ToListAsync(ct);
        return await MapAsync(metrics, ct);
    }

    public async Task<IReadOnlyList<MetricItem>> MapAsync(IReadOnlyList<DiagnosisMetric> metrics, CancellationToken ct)
    {
        var skills = (await catalog.GetSkillsAsync(metrics.Select(m => m.SkillId), ct)).ToDictionary(s => s.Id);
        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        List<MetricItem> items = [];
        foreach (DiagnosisMetric m in metrics)
        {
            if (!skills.TryGetValue(m.SkillId, out CatalogSkill? s))
            {
                continue;
            }

            Discipline d = disciplines[m.DisciplineId];
            items.Add(new MetricItem(
                m.Id, m.DiagnosisId, s.Id, s.Code, s.NameAr, s.NameEn, s.CategoryId, s.CategoryNameAr, s.CategoryNameEn, s.DomainId, s.DomainCode, m.Unit,
                d.Id, d.Code, d.NameAr, d.NameEn, m.SubjectId, m.Respondent.ToString(), m.Required, m.Threshold, m.HigherIsBetter, m.Sequence, s.IsActive));
        }

        return items;
    }
}

internal sealed class ListMetricsHandler(DiagnosisDbContext db, MetricReads reads) : IQueryHandler<ListMetricsQuery, IReadOnlyList<MetricItem>>
{
    public async Task<Result<IReadOnlyList<MetricItem>>> HandleAsync(ListMetricsQuery query, CancellationToken ct = default)
    {
        if (query.DiagnosisId is { } id && !await db.Diagnoses.AnyAsync(d => d.Id == id, ct))
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        return Result.Success(await reads.ListAsync(query.DiagnosisId, ct));
    }
}

/// <summary>Replaces the metric list of a diagnosis (or the core). A new metric is created in the Catalog as a skill
/// under its heading (a new heading under the domain first), which needs <c>catalog.development.manage</c> too.</summary>
internal sealed class SetMetricsHandler(
    DiagnosisDbContext db, MetricReads reads, ICatalogReader catalog, DiagnosisAccess access, LookupReads lookups,
    ICommandHandler<CreateDefinitionCommand<CatalogDefinitions>, DefinitionDetails> createDefinition)
    : ICommandHandler<SetMetricsCommand, IReadOnlyList<MetricItem>>
{
    private const string DevelopmentManage = "catalog.development.manage";

    public async Task<Result<IReadOnlyList<MetricItem>>> HandleAsync(SetMetricsCommand command, CancellationToken ct = default)
    {
        if (command.DiagnosisId is { } id && !await db.Diagnoses.AnyAsync(d => d.Id == id, ct))
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        // Check everything that does not need the Catalog first, so a refused list creates no skills.
        foreach (MetricInput input in command.Metrics)
        {
            if (!Enums.TryParse(input.Respondent, out Respondent _) || input.SkillId is null == input.NewMetric is null)
            {
                return DiagnosisErrors.MetricInvalid;
            }

            if (!MeasureValid(input.Unit, input.Threshold))
            {
                return DiagnosisErrors.MetricScaleInvalid;
            }

            if (input.NewMetric is { } n && (string.IsNullOrWhiteSpace(n.NameAr) || string.IsNullOrWhiteSpace(n.NameEn)
                || n.HeadingId is null && (n.DomainId is null || string.IsNullOrWhiteSpace(n.NewHeadingNameAr) || string.IsNullOrWhiteSpace(n.NewHeadingNameEn))))
            {
                return DiagnosisErrors.MetricInvalid;
            }
        }

        List<Guid> existingSkills = [.. command.Metrics.Where(m => m.SkillId is not null).Select(m => m.SkillId!.Value)];
        if (existingSkills.Count != existingSkills.Distinct().Count())
        {
            return DiagnosisErrors.MetricDuplicate;
        }

        var skills = (await catalog.GetSkillsAsync(existingSkills, ct)).ToDictionary(s => s.Id);
        List<DiagnosisMetric> current = await db.Metrics.Where(m => m.DiagnosisId == command.DiagnosisId).ToListAsync(ct);
        HashSet<Guid> kept = [.. current.Select(m => m.SkillId)];
        if (existingSkills.Any(s => !skills.TryGetValue(s, out CatalogSkill? skill) || !skill.IsActive && !kept.Contains(s)))
        {
            return DiagnosisErrors.MetricSkillInvalid;
        }

        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        Dictionary<Guid, Guid> domainDefaults = await lookups.DomainDefaultsAsync(ct);
        foreach (MetricInput input in command.Metrics.Where(m => m.DisciplineId is not null))
        {
            DiagnosisMetric? old = current.FirstOrDefault(m => m.SkillId == input.SkillId);
            if (!disciplines.TryGetValue(input.DisciplineId!.Value, out Discipline? d) || !d.IsActive && old?.DisciplineId != d.Id)
            {
                return DiagnosisErrors.MetricInvalid;
            }
        }

        // Without a discipline, the domain's default applies (C4): a skill must then be under a domain that has one.
        foreach (MetricInput input in command.Metrics.Where(m => m.DisciplineId is null))
        {
            Guid? domain = input.SkillId is { } sid ? skills[sid].DomainId : input.NewMetric!.DomainId ?? await DomainOfHeadingAsync(input.NewMetric.HeadingId, ct);
            if (domain is null || !domainDefaults.ContainsKey(domain.Value))
            {
                return DiagnosisErrors.DisciplineMissing;
            }
        }

        if (command.Metrics.Any(m => m.NewMetric is not null) && !await access.HoldsOrganizationWideAsync(DevelopmentManage, ct))
        {
            return Error.Forbidden("diagnosis.metrics.new_needs_catalog", "Adding a new metric creates a Catalog skill: it needs the Catalog development permission.");
        }

        List<(MetricInput Input, Guid SkillId, Guid DisciplineId)> resolved = [];
        foreach (MetricInput input in command.Metrics)
        {
            if (input.SkillId is { } skillId)
            {
                resolved.Add((input, skillId, input.DisciplineId ?? domainDefaults[skills[skillId].DomainId!.Value]));
                continue;
            }

            Guid? domain = input.NewMetric!.DomainId ?? await DomainOfHeadingAsync(input.NewMetric.HeadingId, ct);
            Result<Guid> created = await CreateSkillAsync(input.NewMetric!, ct);
            if (created.IsFailure)
            {
                return created.Error;
            }

            resolved.Add((input, created.Value, input.DisciplineId ?? domainDefaults[domain!.Value]));
        }

        db.Metrics.RemoveRange(current.Where(m => !resolved.Any(r => r.SkillId == m.SkillId)));
        int sequence = 0;
        foreach ((MetricInput input, Guid skillId, Guid disciplineId) in resolved)
        {
            DiagnosisMetric metric = current.FirstOrDefault(m => m.SkillId == skillId) ?? Add(command.DiagnosisId, skillId);
            _ = Enums.TryParse(input.Respondent, out Respondent respondent);
            metric.Set(input.Unit, disciplineId, disciplines[disciplineId].NeedsSubject, input.SubjectId, respondent, input.Required, input.Threshold,
                input.HigherIsBetter, ++sequence);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(await reads.ListAsync(command.DiagnosisId, ct));
    }

    /// <summary>A rated metric has no unit and no target; a quantity has a unit (at most 30 characters) and a target.</summary>
    internal static bool MeasureValid(string? unit, decimal? threshold) =>
        string.IsNullOrWhiteSpace(unit)
            ? threshold is null
            : unit.Trim().Length <= DiagnosisMetric.UnitMaxLength && threshold is >= -Domain.Evaluations.EvaluationItem.NumberLimit and <= Domain.Evaluations.EvaluationItem.NumberLimit;

    private async Task<Guid?> DomainOfHeadingAsync(Guid? headingId, CancellationToken ct)
    {
        if (headingId is not { } id)
        {
            return null;
        }

        foreach (CatalogNamed domain in await catalog.GetDomainsAsync(ct))
        {
            if ((await catalog.GetSkillCategoriesAsync(domain.Id, ct)).Any(c => c.Id == id))
            {
                return domain.Id;
            }
        }

        return null;
    }

    private DiagnosisMetric Add(Guid? diagnosisId, Guid skillId)
    {
        var metric = DiagnosisMetric.Create(diagnosisId, skillId);
        db.Metrics.Add(metric);
        return metric;
    }

    private async Task<Result<Guid>> CreateSkillAsync(NewMetricInput n, CancellationToken ct)
    {
        Guid heading;
        if (n.HeadingId is { } given)
        {
            heading = given;
        }
        else
        {
            Result<DefinitionDetails> category = await createDefinition.HandleAsync(new CreateDefinitionCommand<CatalogDefinitions>(
                CatalogDefinitions.SkillCategory,
                new DefinitionInput { Code = NewCode("EVA"), NameAr = n.NewHeadingNameAr!.Trim(), NameEn = n.NewHeadingNameEn!.Trim(), ParentId = n.DomainId }), ct);
            if (category.IsFailure)
            {
                return category.Error;
            }

            heading = category.Value!.Id;
        }

        JsonObject attributes = new()
        {
            ["observableBehavior"] = new JsonObject
            {
                ["ar"] = string.IsNullOrWhiteSpace(n.ObservableBehaviorAr) ? n.NameAr.Trim() : n.ObservableBehaviorAr.Trim(),
                ["en"] = string.IsNullOrWhiteSpace(n.ObservableBehaviorEn) ? n.NameEn.Trim() : n.ObservableBehaviorEn.Trim(),
            },
        };
        Result<DefinitionDetails> skill = await createDefinition.HandleAsync(new CreateDefinitionCommand<CatalogDefinitions>(
            CatalogDefinitions.Skill,
            new DefinitionInput { Code = NewCode("EV"), NameAr = n.NameAr.Trim(), NameEn = n.NameEn.Trim(), ParentId = heading, Attributes = attributes }), ct);
        return skill.IsFailure ? skill.Error : skill.Value!.Id;
    }

    private static string NewCode(string prefix) => $"{prefix}-{Guid.CreateVersion7().ToString("N")[^8..].ToUpperInvariant()}";
}

internal sealed class SearchMetricBankHandler(DiagnosisDbContext db, ICatalogReader catalog) : IQueryHandler<SearchMetricBankQuery, IReadOnlyList<BankItem>>
{
    public async Task<Result<IReadOnlyList<BankItem>>> HandleAsync(SearchMetricBankQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<CatalogSkill> skills = await catalog.SearchSkillsAsync(query.Search, query.DomainId, Math.Clamp(query.Limit, 1, 200), ct);
        Guid[] ids = [.. skills.Select(s => s.Id)];
        List<DiagnosisMetric> uses = await db.Metrics.AsNoTracking().Where(m => ids.Contains(m.SkillId)).ToListAsync(ct);
        return skills.Select(s => new BankItem(
            s.Id, s.Code, s.NameAr, s.NameEn, s.CategoryId, s.CategoryNameAr, s.CategoryNameEn, s.DomainId, s.DomainCode,
            [.. uses.Where(u => u.SkillId == s.Id && u.DiagnosisId is not null).Select(u => u.DiagnosisId!.Value)],
            uses.Any(u => u.SkillId == s.Id && u.DiagnosisId is null))).ToList();
    }
}

internal sealed class GetMetricOptionsHandler(ICatalogReader catalog, LookupReads lookups) : IQueryHandler<GetMetricOptionsQuery, MetricOptions>
{
    public async Task<Result<MetricOptions>> HandleAsync(GetMetricOptionsQuery query, CancellationToken ct = default)
    {
        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        Dictionary<Guid, Guid> defaults = await lookups.DomainDefaultsAsync(ct);
        IReadOnlyList<CatalogNamed> domains = await catalog.GetDomainsAsync(ct);
        List<HeadingOption> headings = [];
        foreach (CatalogNamed domain in domains.Where(d => d.IsActive))
        {
            headings.AddRange((await catalog.GetSkillCategoriesAsync(domain.Id, ct)).Where(c => c.IsActive)
                .Select(c => new HeadingOption(c.Id, c.Code, c.NameAr, c.NameEn, domain.Id)));
        }

        return new MetricOptions(
            [.. disciplines.Values.OrderBy(d => d.Sequence).Select(d => new DisciplineOption(d.Id, d.Code, d.NameAr, d.NameEn, d.NeedsSubject, d.IsActive))],
            [.. domains.Where(d => d.IsActive).Select(d => new DomainOption(d.Id, d.Code, d.NameAr, d.NameEn, defaults.TryGetValue(d.Id, out Guid x) ? x : null))],
            headings);
    }
}
