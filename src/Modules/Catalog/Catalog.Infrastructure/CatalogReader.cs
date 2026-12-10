using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure;

/// <summary>Reads skills, categories, domains and scales for other modules (diagnosis plan A0).</summary>
internal sealed class CatalogReader(CatalogDbContext db) : ICatalogReader
{
    public async Task<IReadOnlyList<CatalogSkill>> GetSkillsAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        Guid[] wanted = [.. ids.Distinct()];
        if (wanted.Length == 0)
        {
            return [];
        }

        List<ReferenceDefinition> skills = await db.Definitions.AsNoTracking().Where(d => d.Type == C.Skill && wanted.Contains(d.Id)).ToListAsync(ct);
        return await MapSkillsAsync(skills, ct);
    }

    public async Task<IReadOnlyList<CatalogSkill>> SearchSkillsAsync(string? search, Guid? domainId, int limit, CancellationToken ct = default)
    {
        IQueryable<ReferenceDefinition> query = db.Definitions.AsNoTracking().Where(d => d.Type == C.Skill && d.Status == DefinitionStatus.Active);
        if (!string.IsNullOrWhiteSpace(search))
        {
            string s = search.Trim();
            query = query.Where(d => EF.Functions.ILike(d.NameAr, $"%{s}%") || EF.Functions.ILike(d.NameEn, $"%{s}%") || EF.Functions.ILike(d.Code, $"%{s}%"));
        }

        List<ReferenceDefinition> skills = await query.OrderBy(d => d.NameEn).Take(domainId is null ? Math.Clamp(limit, 1, 500) : 2000).ToListAsync(ct);
        IReadOnlyList<CatalogSkill> mapped = await MapSkillsAsync(skills, ct);
        return domainId is { } domain ? [.. mapped.Where(s => s.DomainId == domain).Take(Math.Clamp(limit, 1, 500))] : mapped;
    }

    public async Task<IReadOnlyDictionary<string, Guid>> GetSkillIdsByCodeAsync(IEnumerable<string> codes, CancellationToken ct = default)
    {
        string[] wanted = [.. codes.Distinct()];
        return await db.Definitions.AsNoTracking().Where(d => d.Type == C.Skill && wanted.Contains(d.Code)).ToDictionaryAsync(d => d.Code, d => d.Id, ct);
    }

    public async Task<IReadOnlyList<CatalogScale>> GetScalesAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        Guid[] wanted = [.. ids.Distinct()];
        return wanted.Length == 0
            ? []
            : [.. (await db.Definitions.AsNoTracking().Where(d => d.Type == C.EvaluationScale && wanted.Contains(d.Id)).ToListAsync(ct)).Select(ToScale)];
    }

    public async Task<IReadOnlyList<CatalogScale>> ListScalesAsync(CancellationToken ct = default) =>
        [.. (await db.Definitions.AsNoTracking().Where(d => d.Type == C.EvaluationScale).OrderBy(d => d.Code).ToListAsync(ct)).Select(ToScale)];

    public async Task<IReadOnlyDictionary<string, Guid>> GetScaleIdsByCodeAsync(IEnumerable<string> codes, CancellationToken ct = default)
    {
        string[] wanted = [.. codes.Distinct()];
        return await db.Definitions.AsNoTracking().Where(d => d.Type == C.EvaluationScale && wanted.Contains(d.Code)).ToDictionaryAsync(d => d.Code, d => d.Id, ct);
    }

    public async Task<IReadOnlyList<CatalogNamed>> GetDomainsAsync(CancellationToken ct = default) =>
        await db.Definitions.AsNoTracking().Where(d => d.Type == C.Domain).OrderBy(d => d.Sequence)
            .Select(d => new CatalogNamed(d.Id, d.Code, d.NameAr, d.NameEn, d.Status == DefinitionStatus.Active)).ToListAsync(ct);

    public async Task<IReadOnlyList<CatalogNamed>> GetSkillCategoriesAsync(Guid? domainId, CancellationToken ct = default)
    {
        Dictionary<Guid, ReferenceDefinition> categories = await CategoriesAsync(ct);
        Dictionary<Guid, ReferenceDefinition> domains = await db.Definitions.AsNoTracking().Where(d => d.Type == C.Domain).ToDictionaryAsync(d => d.Id, ct);
        return [.. categories.Values
            .Where(c => domainId is null || RootDomain(c.Id, categories, domains)?.Id == domainId)
            .OrderBy(c => c.Sequence)
            .Select(c => new CatalogNamed(c.Id, c.Code, c.NameAr, c.NameEn, c.Status == DefinitionStatus.Active))];
    }

    private Task<Dictionary<Guid, ReferenceDefinition>> CategoriesAsync(CancellationToken ct) =>
        db.Definitions.AsNoTracking().Where(d => d.Type == C.SkillCategory).ToDictionaryAsync(d => d.Id, ct);

    private static ReferenceDefinition? RootDomain(Guid categoryId, Dictionary<Guid, ReferenceDefinition> categories, Dictionary<Guid, ReferenceDefinition> domains)
    {
        Guid? current = categoryId;
        for (int depth = 0; depth < 10 && current is { } id; depth++)
        {
            if (domains.TryGetValue(id, out ReferenceDefinition? domain))
            {
                return domain;
            }

            current = categories.TryGetValue(id, out ReferenceDefinition? category) ? category.ParentId : null;
        }

        return null;
    }

    private async Task<IReadOnlyList<CatalogSkill>> MapSkillsAsync(List<ReferenceDefinition> skills, CancellationToken ct)
    {
        if (skills.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, ReferenceDefinition> categories = await CategoriesAsync(ct);
        Dictionary<Guid, ReferenceDefinition> domains = await db.Definitions.AsNoTracking().Where(d => d.Type == C.Domain).ToDictionaryAsync(d => d.Id, ct);
        List<CatalogSkill> rows = [];
        foreach (ReferenceDefinition s in skills)
        {
            JsonObject attributes = DefinitionAttributes.Parse(s.Attributes);
            JsonNode? behaviour = attributes["observableBehavior"];
            ReferenceDefinition? category = s.ParentId is { } p && categories.TryGetValue(p, out ReferenceDefinition? c) ? c : null;
            ReferenceDefinition? domain = s.ParentId is { } pid ? RootDomain(pid, categories, domains) : null;
            rows.Add(new CatalogSkill(s.Id, s.Code, s.NameAr, s.NameEn, behaviour?["ar"]?.GetValue<string>(), behaviour?["en"]?.GetValue<string>(),
                category?.Id ?? Guid.Empty, category?.NameAr ?? string.Empty, category?.NameEn ?? string.Empty,
                domain?.Id, domain?.Code, domain?.NameAr, domain?.NameEn, s.Revision, s.Status == DefinitionStatus.Active));
        }

        return rows;
    }

    private static CatalogScale ToScale(ReferenceDefinition d)
    {
        JsonObject attributes = DefinitionAttributes.Parse(d.Attributes);
        List<CatalogScaleLevel> levels = [];
        if (attributes["levels"] is JsonArray array)
        {
            foreach (JsonNode? level in array)
            {
                if (level is JsonObject l)
                {
                    levels.Add(new CatalogScaleLevel(
                        l["value"]?.GetValue<int>() ?? 0, l["code"]?.GetValue<string>() ?? string.Empty,
                        l["nameAr"]?.GetValue<string>() ?? string.Empty, l["nameEn"]?.GetValue<string>() ?? string.Empty,
                        l["meetsMastery"]?.GetValue<bool>() ?? false));
                }
            }
        }

        return new CatalogScale(d.Id, d.Code, d.NameAr, d.NameEn, d.Revision, d.Status == DefinitionStatus.Active, [.. levels.OrderBy(l => l.Value)]);
    }
}
