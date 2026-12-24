using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Catalog.Contracts;
using Catalog.Contracts.StandardSet;
using Catalog.Domain.StandardSet;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.StandardSet;

internal sealed class GetStandardSetHandler(CatalogDbContext db) : IQueryHandler<GetStandardSetQuery, StandardSetPage>
{
    public async Task<Result<StandardSetPage>> HandleAsync(GetStandardSetQuery query, CancellationToken ct = default)
    {
        ILookup<string, StandardEntry> entries = await StandardEntries.ReadAsync(db, StandardEntries.Marked(db), ct);
        return new StandardSetPage(
        [
            .. CatalogDefinitions.StandardSetKinds.Select(type =>
                new StandardSetKind(type, CatalogDefinitions.Registry.Get(type).Segment, [.. entries[type]])),
        ]);
    }
}

internal sealed class ListStandardSkillItemsHandler(CatalogDbContext db) : IQueryHandler<ListStandardSkillItemsQuery, IReadOnlyList<StandardEntry>>
{
    public async Task<Result<IReadOnlyList<StandardEntry>>> HandleAsync(ListStandardSkillItemsQuery query, CancellationToken ct = default)
    {
        if (!await db.Definitions.AnyAsync(d => d.Id == query.DisciplineId && d.Type == CatalogDefinitions.Discipline, ct))
        {
            return StandardEntries.NotFound;
        }

        string ofDiscipline = new JsonObject { ["discipline"] = query.DisciplineId.ToString() }.ToJsonString();
        ILookup<string, StandardEntry> entries = await StandardEntries.ReadAsync(db, StandardEntries.Marked(db)
            .Where(d => d.Type == CatalogDefinitions.SkillItem && EF.Functions.JsonContains(d.Attributes, ofDiscipline)), ct);
        return Result.Success<IReadOnlyList<StandardEntry>>([.. entries[CatalogDefinitions.SkillItem]]);
    }
}

internal sealed class SetStandardEntryHandler(CatalogDbContext db, ICurrentUser user, TimeProvider clock) : ICommandHandler<SetStandardEntryCommand>
{
    public async Task<Result> HandleAsync(SetStandardEntryCommand command, CancellationToken ct = default)
    {
        string? type = await db.Definitions.Where(d => d.Id == command.EntryId).Select(d => d.Type).FirstOrDefaultAsync(ct);
        if (type is null)
        {
            return StandardEntries.NotFound;
        }

        if (!CatalogDefinitions.StandardSetKinds.Contains(type))
        {
            return Error.BadRequest("catalog.standard_set.kind_not_allowed", "Entries of this kind cannot be in the standard set.");
        }

        StandardSetEntry? mark = await db.StandardSetEntries.FirstOrDefaultAsync(e => e.DefinitionId == command.EntryId, ct);
        if (command.InStandardSet && mark is null)
        {
            db.StandardSetEntries.Add(StandardSetEntry.Create(command.EntryId, clock.GetUtcNow(), user.UserId));
        }
        else if (!command.InStandardSet && mark is not null)
        {
            db.StandardSetEntries.Remove(mark);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class StandardEntries
{
    public static readonly Error NotFound = Error.NotFound("catalog.standard_set.entry_not_found", "The catalog entry was not found.");

    public static IQueryable<ReferenceDefinition> Marked(CatalogDbContext db) =>
        db.Definitions.AsNoTracking().Where(d => db.StandardSetEntries.Any(e => e.DefinitionId == d.Id));

    /// <summary>The rows by type, each in the order of its code.</summary>
    public static async Task<ILookup<string, StandardEntry>> ReadAsync(CatalogDbContext db, IQueryable<ReferenceDefinition> marked, CancellationToken ct)
    {
        List<ReferenceDefinition> rows = await marked.OrderBy(d => d.Code).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(db.Definitions, rows, ct);
        return rows.ToLookup(d => d.Type, d => new StandardEntry(
            d.Id, d.Code, d.NameAr, d.NameEn, d.ParentId, d.IsActive, effective[d.Id], d.ReviewedAt is not null, JsonElement.Parse(d.Attributes)));
    }
}
