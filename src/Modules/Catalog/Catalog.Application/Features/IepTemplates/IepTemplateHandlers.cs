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

internal sealed class ListOfferedIepTemplatesHandler(IIepTemplateDirectory templates)
    : IQueryHandler<ListOfferedIepTemplatesQuery, IReadOnlyList<IepTemplate>>
{
    public async Task<Result<IReadOnlyList<IepTemplate>>> HandleAsync(ListOfferedIepTemplatesQuery query, CancellationToken ct = default) =>
        Result.Success(await templates.GetOfferedAsync(ct));
}

internal sealed class GetStartingIepTemplateHandler(IIepTemplateDirectory templates) : IQueryHandler<GetStartingIepTemplateQuery, StartingIepTemplate>
{
    public async Task<Result<StartingIepTemplate>> HandleAsync(GetStartingIepTemplateQuery query, CancellationToken ct = default) =>
        (await templates.GetStartingAsync([query.AgeMonths], ct))[query.AgeMonths];
}

internal sealed class IepTemplateDirectory(CatalogDbContext db) : IIepTemplateDirectory
{
    public async Task<IReadOnlyDictionary<int, StartingIepTemplate>> GetStartingAsync(IReadOnlyCollection<int> agesInMonths, CancellationToken ct = default)
    {
        IReadOnlyList<LinkedAgeRange> ranges = await GetAgeRangesAsync(ct);
        IReadOnlyList<IepTemplate> templates = await GetOfferedAsync(ct);
        return agesInMonths.Distinct().ToDictionary(age => age, age =>
        {
            LinkedAgeRange? range = ranges.SingleOrDefault(r => new AgeSpan(r.StartMonths, r.EndMonths).Holds(age));
            return new StartingIepTemplate(
                range, templates.FirstOrDefault(t => range is not null && t.DefaultOf.Contains(range.Id)) ?? templates.Single(t => t.IsStandard));
        });
    }

    public async Task<IReadOnlyList<LinkedAgeRange>> GetAgeRangesAsync(CancellationToken ct = default)
    {
        List<ReferenceDefinition> ranges = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.AgeRange && d.Status == DefinitionStatus.Active).ToListAsync(ct);
        return [.. ranges.Select(AgeRangeReader.Read).OrderBy(r => r.StartMonths)];
    }

    public async Task<IReadOnlyList<IepTemplate>> GetOfferedAsync(CancellationToken ct = default)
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
