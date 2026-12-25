using System.Text.Json;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.AgeRanges;
using Catalog.Application.Features.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.IepTemplates;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.IepTemplates;

internal sealed class ListOfferedIepTemplatesHandler(CatalogDbContext db) : IQueryHandler<ListOfferedIepTemplatesQuery, IReadOnlyList<IepTemplate>>
{
    public async Task<Result<IReadOnlyList<IepTemplate>>> HandleAsync(ListOfferedIepTemplatesQuery query, CancellationToken ct = default) =>
        Result.Success(await OfferedIepTemplates.ReadAsync(db, ct));
}

internal sealed class GetStartingIepTemplateHandler(CatalogDbContext db) : IQueryHandler<GetStartingIepTemplateQuery, StartingIepTemplate>
{
    public async Task<Result<StartingIepTemplate>> HandleAsync(GetStartingIepTemplateQuery query, CancellationToken ct = default)
    {
        if (query.AgeMonths < 0)
        {
            return new ValidationError([new("ageMonths", "validation.out_of_range", "An age is 0 months or more.")]);
        }

        List<ReferenceDefinition> ranges = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.AgeRange && d.Status == DefinitionStatus.Active).ToListAsync(ct);
        ReferenceDefinition? range = ranges.SingleOrDefault(r => AgeSpan.Of(r).Holds(query.AgeMonths));
        IReadOnlyList<IepTemplate> templates = await OfferedIepTemplates.ReadAsync(db, ct);
        return new StartingIepTemplate(
            range is null ? null : AgeRangeReader.Read(range),
            templates.FirstOrDefault(t => range is not null && t.DefaultOf.Contains(range.Id)) ?? templates.Single(t => t.IsStandard));
    }
}

internal static class OfferedIepTemplates
{
    public static async Task<IReadOnlyList<IepTemplate>> ReadAsync(CatalogDbContext db, CancellationToken ct)
    {
        List<ReferenceDefinition> rows = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.IepTemplate && d.Status == DefinitionStatus.Active)
            .OrderByDescending(d => d.Code == CatalogDefinitions.StandardTemplateCode).ThenBy(d => d.Code).ToListAsync(ct);
        ILookup<Guid, LinkedAgeRange> ageRanges = await AgeRangeReader.OfAsync(db, rows.Select(r => r.Id), ct);
        IReadOnlyDictionary<Guid, Guid> defaults = await AgeRangeReader.DefaultTemplatesAsync(db, ct);
        return
        [
            .. rows.Select(r => new IepTemplate(
                r.Id, r.Code, r.NameAr, r.NameEn, r.Code == CatalogDefinitions.StandardTemplateCode, r.ReviewedAt is not null,
                JsonSerializer.Deserialize<IepTemplateSettings>(r.Attributes, JsonSerializerOptions.Web)!,
                [.. ageRanges[r.Id]], [.. ageRanges[r.Id].Select(a => a.Id).Where(a => defaults[a] == r.Id)])),
        ];
    }
}
