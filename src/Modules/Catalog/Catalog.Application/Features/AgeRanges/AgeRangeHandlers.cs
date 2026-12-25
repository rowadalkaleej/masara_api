using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Catalog.Application.Features.Definitions;
using Catalog.Application.Features.StandardSet;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.StandardSet;
using Catalog.Domain.AgeRanges;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.AgeRanges;

internal sealed class GetAgeRangeLinksHandler(CatalogDbContext db) : IQueryHandler<GetAgeRangeLinksQuery, AgeRangeLinksPage>
{
    public async Task<Result<AgeRangeLinksPage>> HandleAsync(GetAgeRangeLinksQuery query, CancellationToken ct = default) =>
        await AgeRangeReader.ExistsAsync(db, query.AgeRangeId, ct) ? await AgeRangeReader.PageAsync(db, query.AgeRangeId, ct) : AgeRangeReader.NotFound;
}

internal sealed class SetDefaultTemplateHandler(CatalogDbContext db, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<SetDefaultTemplateCommand, AgeRangeLinksPage>
{
    public async Task<Result<AgeRangeLinksPage>> HandleAsync(SetDefaultTemplateCommand command, CancellationToken ct = default)
    {
        if (!await AgeRangeReader.ExistsAsync(db, command.AgeRangeId, ct))
        {
            return AgeRangeReader.NotFound;
        }

        if (!await db.Definitions.AnyAsync(d => d.Id == command.TemplateId && d.Type == CatalogDefinitions.IepTemplate && d.Status == DefinitionStatus.Active
                && db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == CatalogDefinitions.AgeRangeLinks && l.TargetId == command.AgeRangeId), ct))
        {
            return Error.Conflict("catalog.age_ranges.template_not_linked", "Choose an active IEP template that is linked to this Age range.");
        }

        DefaultTemplate? mark = await db.DefaultTemplates.FirstOrDefaultAsync(m => m.AgeRangeId == command.AgeRangeId, ct);
        if (mark is null)
        {
            db.DefaultTemplates.Add(DefaultTemplate.Create(command.AgeRangeId, command.TemplateId, clock.GetUtcNow(), user.UserId));
        }
        else if (mark.TemplateId != command.TemplateId)
        {
            mark.Mark(command.TemplateId, clock.GetUtcNow(), user.UserId);
        }

        await db.SaveChangesAsync(ct);
        return await AgeRangeReader.PageAsync(db, command.AgeRangeId, ct);
    }
}

/// <summary>The one reading of the links between entries and Age ranges.</summary>
internal static class AgeRangeReader
{
    public static readonly Error NotFound = Error.NotFound("catalog.age_ranges.not_found", "The Age range was not found.");

    public static Task<bool> ExistsAsync(CatalogDbContext db, Guid id, CancellationToken ct) =>
        db.Definitions.AnyAsync(d => d.Id == id && d.Type == CatalogDefinitions.AgeRange, ct);

    /// <summary>The Age ranges each entry is linked to, from the youngest, the inactive ones too: an entry whose only range
    /// is inactive does not fit every age.</summary>
    public static async Task<ILookup<Guid, LinkedAgeRange>> OfAsync(CatalogDbContext db, IEnumerable<Guid> entryIds, CancellationToken ct)
    {
        Guid[] ids = [.. entryIds];
        var links = await (
            from link in db.DefinitionLinks.AsNoTracking()
            join range in db.Definitions.AsNoTracking() on link.TargetId equals range.Id
            where link.Name == CatalogDefinitions.AgeRangeLinks && ids.Contains(link.SourceId)
            select new { link.SourceId, range }).ToListAsync(ct);
        return links.Select(l => (l.SourceId, Range: Read(l.range))).OrderBy(l => l.Range.StartMonths).ThenBy(l => l.Range.Code, StringComparer.Ordinal)
            .ToLookup(l => l.SourceId, l => l.Range);
    }

    /// <summary>The default IEP template of every Age range that has an active one linked: the marked one, else the one linked
    /// first.</summary>
    public static async Task<IReadOnlyDictionary<Guid, Guid>> DefaultTemplatesAsync(CatalogDbContext db, CancellationToken ct)
    {
        var links = await (
            from link in db.DefinitionLinks.AsNoTracking()
            join template in db.Definitions.AsNoTracking() on link.SourceId equals template.Id
            where link.Name == CatalogDefinitions.AgeRangeLinks && template.Type == CatalogDefinitions.IepTemplate && template.Status == DefinitionStatus.Active
            orderby link.Number
            select new { AgeRangeId = link.TargetId, TemplateId = template.Id }).ToListAsync(ct);
        Dictionary<Guid, Guid> marked = await db.DefaultTemplates.AsNoTracking().ToDictionaryAsync(m => m.AgeRangeId, m => m.TemplateId, ct);
        return links.GroupBy(l => l.AgeRangeId, l => l.TemplateId).ToDictionary(g => g.Key,
            g => marked.TryGetValue(g.Key, out Guid template) && g.Contains(template) ? template : g.First());
    }

    public static LinkedAgeRange Read(ReferenceDefinition range)
    {
        var span = AgeSpan.Of(range);
        return new(range.Id, range.Code, range.NameAr, range.NameEn, (int)span.Start, (int)span.End, range.IsActive);
    }

    public static async Task<AgeRangeLinksPage> PageAsync(CatalogDbContext db, Guid ageRangeId, CancellationToken ct)
    {
        ILookup<string, StandardEntry> entries = await StandardEntries.ReadAsync(db, db.Definitions.AsNoTracking().Where(d =>
            db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == CatalogDefinitions.AgeRangeLinks && l.TargetId == ageRangeId)), ct);
        return new AgeRangeLinksPage((await DefaultTemplatesAsync(db, ct)).TryGetValue(ageRangeId, out Guid template) ? template : null,
        [
            .. CatalogDefinitions.Registry.All.Where(s => s.Link(CatalogDefinitions.AgeRangeLinks) is not null)
                .Select(s => new StandardSetKind(s.Key, s.Segment, [.. entries[s.Key]])),
        ]);
    }
}
