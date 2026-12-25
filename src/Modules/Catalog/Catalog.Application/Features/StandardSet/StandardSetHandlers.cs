using System.Text.Json.Nodes;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Catalog.Application.Features.Entries;
using Catalog.Contracts;
using Catalog.Contracts.Entries;
using Catalog.Contracts.StandardSet;
using Catalog.Domain;
using Catalog.Domain.StandardSet;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.StandardSet;

internal sealed class GetStandardSetHandler(CatalogDbContext db) : IQueryHandler<GetStandardSetQuery, StandardSetPage>
{
    public async Task<Result<StandardSetPage>> HandleAsync(GetStandardSetQuery query, CancellationToken ct = default)
    {
        ILookup<string, CatalogEntry> entries = await CatalogEntries.ReadAsync(db, StandardSet.Marked(db), ct);
        return new StandardSetPage(
        [
            .. CatalogDefinitions.StandardSetKinds.Select(type =>
                new CatalogEntryKind(type, CatalogDefinitions.Registry.Get(type).Segment, [.. entries[type]])),
        ]);
    }
}

internal sealed class ListStandardSkillItemsHandler(CatalogDbContext db) : IQueryHandler<ListStandardSkillItemsQuery, IReadOnlyList<CatalogEntry>>
{
    public async Task<Result<IReadOnlyList<CatalogEntry>>> HandleAsync(ListStandardSkillItemsQuery query, CancellationToken ct = default)
    {
        if (!await db.Definitions.AnyAsync(d => d.Id == query.DisciplineId && d.Type == CatalogDefinitions.Discipline, ct))
        {
            return CatalogErrors.StandardSetEntryNotFound;
        }

        string ofDiscipline = new JsonObject { [A.Discipline] = query.DisciplineId.ToString() }.ToJsonString();
        ILookup<string, CatalogEntry> entries = await CatalogEntries.ReadAsync(db, StandardSet.Marked(db)
            .Where(d => d.Type == CatalogDefinitions.SkillItem && EF.Functions.JsonContains(d.Attributes, ofDiscipline)), ct);
        return Result.Success<IReadOnlyList<CatalogEntry>>([.. entries[CatalogDefinitions.SkillItem].Where(e => e.IsEffectivelyActive)]);
    }
}

internal sealed class SetStandardEntryHandler(CatalogDbContext db, ICurrentUser user, TimeProvider clock) : ICommandHandler<SetStandardEntryCommand>
{
    public async Task<Result> HandleAsync(SetStandardEntryCommand command, CancellationToken ct = default)
    {
        string? type = await db.Definitions.Where(d => d.Id == command.EntryId).Select(d => d.Type).FirstOrDefaultAsync(ct);
        if (type is null)
        {
            return CatalogErrors.StandardSetEntryNotFound;
        }

        if (!CatalogDefinitions.StandardSetKinds.Contains(type))
        {
            return CatalogErrors.StandardSetKindNotAllowed;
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

internal static class StandardSet
{
    /// <summary>The entries that are in it, the inactive ones too.</summary>
    public static IQueryable<ReferenceDefinition> Marked(CatalogDbContext db) =>
        db.Definitions.AsNoTracking().Where(d => db.StandardSetEntries.Any(e => e.DefinitionId == d.Id));
}
