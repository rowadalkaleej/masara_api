using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Catalog.Contracts.Gaps;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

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
    private const string FormDiscipline = DefinitionLinks.AttributePrefix + A.Discipline;

    /// <summary>What a gap says of an entry.</summary>
    private sealed record Entry(Guid Id, string Type, string Code, string NameAr, string NameEn, Guid? ParentId);

    /// <summary>The entry kinds that can have a gap.</summary>
    public static IReadOnlyList<string> Types { get; } =
        [CatalogDefinitions.MedicalCategory, CatalogDefinitions.MedicalDiagnosis, CatalogDefinitions.SkillItem, CatalogDefinitions.Discipline];

    /// <summary>The gaps of the whole catalog, or of one entry.</summary>
    public static async Task<IReadOnlyList<CatalogGap>> ReadAsync(CatalogDbContext db, Guid? entryId, CancellationToken ct)
    {
        string[] types = [.. Types];
        List<Entry> entries = await db.Definitions
            .Where(d => types.Contains(d.Type) && d.Status == DefinitionStatus.Active && (entryId == null || d.Id == entryId)).OrderBy(d => d.Code)
            .Select(d => new Entry(d.Id, d.Type, d.Code, d.NameAr, d.NameEn, d.ParentId)).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(
            db.Definitions, [.. entries.Select(e => new DefinitionState(e.Id, e.ParentId, true))], ct);
        entries.RemoveAll(e => !effective[e.Id]);

        // What each entry is linked to by an active entry, from whichever side the link is stored. A diagnosis also has the
        // links of its category. A session form that was never published counts as an inactive one: no IEP gets it.
        Guid[] ids = [.. entries.Select(e => e.Id).Concat(entries.Select(e => e.ParentId).OfType<Guid>())];
        var links = await db.DefinitionLinks
            .Where(l => ids.Contains(l.SourceId)
                || ids.Contains(l.TargetId) && (l.SourceType == CatalogDefinitions.Objective || l.SourceType == CatalogDefinitions.SessionForm))
            .Select(l => new { l.SourceId, l.SourceType, l.TargetId, l.TargetType }).ToListAsync(ct);
        Guid[] others = [.. links.SelectMany(l => new[] { l.SourceId, l.TargetId }).Distinct()];
        List<DefinitionState> states = await db.Definitions.Where(d => others.Contains(d.Id))
            .Select(d => new DefinitionState(d.Id, d.ParentId, d.Status == DefinitionStatus.Active
                && (d.Type != CatalogDefinitions.SessionForm || db.SessionFormVersions.Any(v => v.SessionFormId == d.Id)))).ToListAsync(ct);
        HashSet<Guid> active = [.. (await EffectiveStatus.ComputeAsync(db.Definitions, states, ct)).Where(s => s.Value).Select(s => s.Key)];
        HashSet<(Guid Entry, string Type)> has =
        [
            .. links.Where(l => active.Contains(l.TargetId)).Select(l => (l.SourceId, l.TargetType)),
            .. links.Where(l => active.Contains(l.SourceId)).Select(l => (l.TargetId, l.SourceType)),
        ];
        bool sharedDefault = await db.Definitions.AnyAsync(d => d.Type == CatalogDefinitions.SessionForm && d.Status == DefinitionStatus.Active
            && db.SessionFormVersions.Any(v => v.SessionFormId == d.Id)
            && !db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == FormDiscipline), ct);

        return
        [
            .. from gap in CatalogGaps.All
               from entry in entries
               where IsMissing(gap, entry)
               select new CatalogGap(gap, entry.Type, CatalogDefinitions.Registry.Get(entry.Type).Segment,
                   new EntryName(entry.Id, entry.Code, entry.NameAr, entry.NameEn)),
        ];

        bool IsMissing(string gap, Entry entry) => (gap, entry.Type) switch
        {
            (CatalogGaps.NoRequiredSpecialization, CatalogDefinitions.MedicalCategory or CatalogDefinitions.MedicalDiagnosis) =>
                !HasA(CatalogDefinitions.Specialization, entry),
            (CatalogGaps.NoDiscipline, CatalogDefinitions.MedicalDiagnosis) => !HasA(CatalogDefinitions.Discipline, entry),
            (CatalogGaps.NoSkillItem, CatalogDefinitions.MedicalDiagnosis) => !HasA(CatalogDefinitions.SkillItem, entry),
            (CatalogGaps.NoObjective, CatalogDefinitions.SkillItem) => !HasA(CatalogDefinitions.Objective, entry),
            (CatalogGaps.NoSessionForm, CatalogDefinitions.Discipline) => !sharedDefault && !HasA(CatalogDefinitions.SessionForm, entry),
            _ => false,
        };

        bool HasA(string type, Entry entry) =>
            has.Contains((entry.Id, type)) || entry.ParentId is { } parent && has.Contains((parent, type));
    }
}
