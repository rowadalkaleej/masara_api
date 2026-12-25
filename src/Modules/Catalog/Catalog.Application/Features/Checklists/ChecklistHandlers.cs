using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Definitions;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Domain.Checklists;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Checklists;

internal sealed class GetChecklistHandler(CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine)
    : IQueryHandler<GetChecklistQuery, ChecklistDetails>
{
    public async Task<Result<ChecklistDetails>> HandleAsync(GetChecklistQuery query, CancellationToken ct = default)
    {
        Result<DefinitionDetails> entry = await engine.GetAsync(CatalogDefinitions.Checklist, query.Id, ct);
        return entry.IsSuccess ? await ChecklistPages.ReadAsync(db, entry.Value!, ct) : entry.Error;
    }
}

internal sealed class CreateChecklistHandler(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateChecklistCommand, ChecklistDetails>
{
    public async Task<Result<ChecklistDetails>> HandleAsync(CreateChecklistCommand command, CancellationToken ct = default)
    {
        Result<DefinitionDetails> entry = await engine.CreateAsync(CatalogDefinitions.Checklist, command.Input, ct);
        if (entry.IsFailure)
        {
            return entry.Error;
        }

        Result<IReadOnlyList<ChecklistItemRef>> items = await new ChecklistItemWriter(db, engine)
            .SaveAsync(ChecklistChange.Of(entry.Value!, null), command.Input.Items ?? [], [], ct);
        if (items.IsFailure)
        {
            return items.Error;
        }

        db.ChecklistVersions.Add(ChecklistVersion.Create(entry.Value!.Id, 1, ChecklistReads.Serialize(items.Value!), clock.GetUtcNow(), user.UserId));
        await db.SaveChangesAsync(ct);
        return await ChecklistPages.ReadAsync(db, entry.Value, ct);
    }
}

/// <summary>A hand edit: of the current version in place, or of a new one when a diagnosis started with it.</summary>
internal sealed class UpdateChecklistHandler(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<UpdateChecklistCommand, ChecklistDetails>
{
    public async Task<Result<ChecklistDetails>> HandleAsync(UpdateChecklistCommand command, CancellationToken ct = default)
    {
        await ChecklistPages.LockAsync(db, command.Id, ct);
        Result<DefinitionDetails> before = await engine.GetAsync(CatalogDefinitions.Checklist, command.Id, ct);
        if (before.IsFailure)
        {
            return before.Error;
        }

        ChecklistVersion current = await db.CurrentChecklistVersions().FirstAsync(v => v.ChecklistId == command.Id, ct);
        ChecklistContent content = await ChecklistReads.ReadAsync(db, current, ct);
        if (command.ExpectedVersion is { } expected && expected != Math.Max(before.Value!.Version, content.Stamp))
        {
            return ConcurrencyErrors.Conflict;
        }

        Result<DefinitionDetails> entry = await engine.UpdateAsync(CatalogDefinitions.Checklist, command.Id, command.Input, null, ct);
        if (entry.IsFailure)
        {
            return entry.Error;
        }

        IReadOnlyList<ChecklistItemRef> refs = ChecklistReads.ItemsOf(current);
        var change = ChecklistChange.Of(entry.Value!, before.Value);
        bool edited = change.Reworded || change.Moved || change.HasNewRule;
        bool relisted = false;
        if (command.Input.Items is not null || change.Moved || change.HasNewRule)
        {
            ChecklistItemWriter writer = new(db, engine);
            Result<IReadOnlyList<ChecklistItemRef>> items = await writer.SaveAsync(change, command.Input.Items ?? [.. content.Items.Select(ChecklistPages.AsSent)],
                content.Items, ct);
            if (items.IsFailure)
            {
                return items.Error;
            }

            relisted = !refs.SequenceEqual(items.Value!);
            edited |= writer.HasWritten || relisted;
            refs = items.Value!;
        }

        if (edited && current.UsedAt is not null)
        {
            db.ChecklistVersions.Add(ChecklistVersion.Create(command.Id, current.Number + 1, ChecklistReads.Serialize(refs), clock.GetUtcNow(), user.UserId));
        }
        else if (relisted)
        {
            current.SetItems(ChecklistReads.Serialize(refs));
        }

        await db.SaveChangesAsync(ct);
        return await ChecklistPages.ReadAsync(db, entry.Value!, ct);
    }
}

/// <summary>Freezes the version a diagnosis started with, once: told again, it does nothing.</summary>
internal sealed class DiagnosisStartedWithChecklistHandler(CatalogDbContext db) : IIntegrationEventHandler<DiagnosisStartedWithChecklist>
{
    public async Task HandleAsync(DiagnosisStartedWithChecklist @event, CancellationToken ct)
    {
        await ChecklistPages.LockAsync(db, @event.ChecklistId, ct);
        ChecklistVersion version = await db.ChecklistVersions.FirstOrDefaultAsync(v => v.ChecklistId == @event.ChecklistId && v.Number == @event.Version, ct)
            ?? throw new InvalidOperationException($"A diagnosis started with version {@event.Version} of checklist {@event.ChecklistId}, which the catalog does not have.");
        if (version.UsedAt is null)
        {
            ChecklistSnapshot content = await ChecklistReads.SnapshotAsync(db, version, ct);
            version.Use(JsonSerializer.Serialize(content, JsonSerializerOptions.Web), @event.OccurredAtUtc);
        }
    }
}

internal sealed class ListChecklistVersionsHandler(CatalogDbContext db, IUserNameLookup userNames)
    : IQueryHandler<ListChecklistVersionsQuery, IReadOnlyList<ChecklistVersionSummary>>
{
    public async Task<Result<IReadOnlyList<ChecklistVersionSummary>>> HandleAsync(ListChecklistVersionsQuery query, CancellationToken ct = default)
    {
        List<ChecklistVersion> versions = await db.ChecklistVersions.AsNoTracking()
            .Where(v => v.ChecklistId == query.Id).OrderByDescending(v => v.Number).ToListAsync(ct);
        if (versions.Count == 0)
        {
            return Error.NotFound("catalog.checklists.not_found", "The checklist was not found.");
        }

        IReadOnlyDictionary<Guid, string> names = await userNames.GetNamesAsync(versions.Select(v => v.CreatedBy).OfType<Guid>().Distinct(), ct);
        return Result.Success<IReadOnlyList<ChecklistVersionSummary>>(
        [
            .. versions.Select((v, i) => new ChecklistVersionSummary(
                v.Number, i == 0, v.UsedAt is not null, ChecklistReads.ItemsOf(v).Count, v.CreatedAt, v.CreatedBy,
                v.CreatedBy is { } by ? names.GetValueOrDefault(by) : null)),
        ]);
    }
}

internal sealed class GetChecklistVersionHandler(CatalogDbContext db) : IQueryHandler<GetChecklistVersionQuery, ChecklistVersionDetails>
{
    public async Task<Result<ChecklistVersionDetails>> HandleAsync(GetChecklistVersionQuery query, CancellationToken ct = default)
    {
        if (await db.ChecklistVersions.AsNoTracking().FirstOrDefaultAsync(v => v.ChecklistId == query.Id && v.Number == query.Number, ct) is not { } version)
        {
            return Error.NotFound("catalog.checklists.version_not_found", "The checklist has no version with this number.");
        }

        ChecklistSnapshot content = await ChecklistReads.SnapshotAsync(db, version, ct);
        bool isCurrent = !await db.ChecklistVersions.AnyAsync(v => v.ChecklistId == query.Id && v.Number > query.Number, ct);
        return new ChecklistVersionDetails(
            version.ChecklistId, version.Number, isCurrent, version.UsedAt is not null, version.CreatedAt,
            content.NameAr, content.NameEn, content.DescriptionAr, content.DescriptionEn, content.Discipline, content.MasteryRule,
            ChecklistReads.Sections(content.Items));
    }
}

internal static class ChecklistPages
{
    /// <summary>One change of a checklist at a time: of two edits, or of an edit and a diagnosis that starts, the second
    /// sees what the first did.</summary>
    public static Task LockAsync(CatalogDbContext db, Guid checklistId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM catalog.definitions WHERE \"Id\" = {checklistId} FOR UPDATE", ct);

    public static async Task<ChecklistDetails> ReadAsync(CatalogDbContext db, DefinitionDetails entry, CancellationToken ct)
    {
        ChecklistVersion current = await db.CurrentChecklistVersions().AsNoTracking().FirstAsync(v => v.ChecklistId == entry.Id, ct);
        ChecklistContent content = await ChecklistReads.ReadAsync(db, current, ct);
        return new ChecklistDetails(entry, Math.Max(entry.Version, content.Stamp), current.Number, current.UsedAt is not null,
            ChecklistReads.Sections(content.Items));
    }

    /// <summary>An item as the form sends it back unchanged.</summary>
    public static ChecklistItemInput AsSent(ChecklistItem i) =>
        new(i.Id, i.Section, i.Name, i.Type, i.Unit, i.Target, i.Direction, i.AgeFromMonths, i.AgeToMonths, i.SkillArea.Id,
            i.Goal, i.Subject, i.Strategy?.Id, i.HomeActivity);
}
