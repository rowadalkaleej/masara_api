using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Catalog.Contracts.Gaps;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Gaps;

internal sealed class ListCatalogGapsHandler(CatalogDbContext db) : IQueryHandler<ListCatalogGapsQuery, IReadOnlyList<CatalogGap>>
{
    public async Task<Result<IReadOnlyList<CatalogGap>>> HandleAsync(ListCatalogGapsQuery query, CancellationToken ct = default) =>
        Result.Success(await CatalogGapReader.ReadAsync(db, null, ct));
}

/// <summary>The warnings of a saved entry are its rows of the gaps list, so the two never disagree.</summary>
internal sealed class CatalogGapWarnings(CatalogDbContext db) : IDefinitionWarnings
{
    public async Task<IReadOnlyList<string>> FindAsync(Guid definitionId, string type, CancellationToken ct = default) =>
        CatalogGapReader.Types.Contains(type) ? [.. (await CatalogGapReader.ReadAsync(db, definitionId, ct)).Select(g => g.Gap)] : [];
}

internal static class CatalogGapReader
{
    private const string FormDiscipline = DefinitionLinks.AttributePrefix + "discipline";

    /// <summary>The entry kinds that can have a gap.</summary>
    public static IReadOnlyList<string> Types { get; } =
        [CatalogDefinitions.MedicalCategory, CatalogDefinitions.MedicalDiagnosis, CatalogDefinitions.SkillItem, CatalogDefinitions.Discipline];

    /// <summary>The gaps of the whole catalog, or of one entry.</summary>
    public static async Task<IReadOnlyList<CatalogGap>> ReadAsync(CatalogDbContext db, Guid? entryId, CancellationToken ct)
    {
        string[] types = [.. Types];
        List<ReferenceDefinition> entries = await ActiveAsync(db, db.Definitions
            .Where(d => types.Contains(d.Type) && (entryId == null || d.Id == entryId)).OrderBy(d => d.Code), ct);

        // What each entry is linked to by an active entry, from whichever side the link is stored. A diagnosis also has the
        // links of its category.
        Guid[] ids = [.. entries.Select(e => e.Id).Concat(entries.Select(e => e.ParentId).OfType<Guid>())];
        List<DefinitionLink> links = await db.DefinitionLinks.AsNoTracking()
            .Where(l => ids.Contains(l.SourceId)
                || ids.Contains(l.TargetId) && (l.SourceType == CatalogDefinitions.Objective || l.SourceType == CatalogDefinitions.SessionForm))
            .ToListAsync(ct);
        Guid[] others = [.. links.SelectMany(l => new[] { l.SourceId, l.TargetId }).Distinct()];
        HashSet<Guid> active = [.. (await ActiveAsync(db, db.Definitions.Where(d => others.Contains(d.Id)), ct)).Select(d => d.Id)];
        HashSet<(Guid Entry, string Type)> has =
        [
            .. links.Where(l => active.Contains(l.TargetId)).Select(l => (l.SourceId, l.TargetType)),
            .. links.Where(l => active.Contains(l.SourceId)).Select(l => (l.TargetId, l.SourceType)),
        ];
        bool sharedDefault = await db.Definitions.AnyAsync(d => d.Type == CatalogDefinitions.SessionForm && d.Status == DefinitionStatus.Active
            && !db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == FormDiscipline), ct);

        return
        [
            .. from gap in CatalogGaps.All
               from entry in entries
               where IsMissing(gap, entry)
               select new CatalogGap(gap, entry.Type, CatalogDefinitions.Registry.Get(entry.Type).Segment,
                   new EntryName(entry.Id, entry.Code, entry.NameAr, entry.NameEn)),
        ];

        bool IsMissing(string gap, ReferenceDefinition entry) => (gap, entry.Type) switch
        {
            (CatalogGaps.NoRequiredSpecialization, CatalogDefinitions.MedicalCategory or CatalogDefinitions.MedicalDiagnosis) =>
                !HasA(CatalogDefinitions.Specialization, entry),
            (CatalogGaps.NoDiscipline, CatalogDefinitions.MedicalDiagnosis) => !HasA(CatalogDefinitions.Discipline, entry),
            (CatalogGaps.NoSkillItem, CatalogDefinitions.MedicalDiagnosis) => !HasA(CatalogDefinitions.SkillItem, entry),
            (CatalogGaps.NoObjective, CatalogDefinitions.SkillItem) => !HasA(CatalogDefinitions.Objective, entry),
            (CatalogGaps.NoSessionForm, CatalogDefinitions.Discipline) => !sharedDefault && !HasA(CatalogDefinitions.SessionForm, entry),
            _ => false,
        };

        bool HasA(string type, ReferenceDefinition entry) =>
            has.Contains((entry.Id, type)) || entry.ParentId is { } parent && has.Contains((parent, type));
    }

    private static async Task<List<ReferenceDefinition>> ActiveAsync(CatalogDbContext db, IQueryable<ReferenceDefinition> wanted, CancellationToken ct)
    {
        List<ReferenceDefinition> rows = await wanted.AsNoTracking().Where(d => d.Status == DefinitionStatus.Active).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(db.Definitions, rows, ct);
        return [.. rows.Where(r => effective[r.Id])];
    }
}
