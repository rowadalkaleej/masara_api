using System.Text.Json.Nodes;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Catalog.Application.Features.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.OwnText;
using Catalog.Domain;
using Catalog.Domain.OwnText;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.OwnText;

/// <summary>Puts an approved Pending objective in the waiting list and tells that it waits, once: told again, before or after
/// the decision, it does nothing.</summary>
internal sealed class PendingObjectiveApprovedHandler(CatalogDbContext db, TimeProvider clock) : IIntegrationEventHandler<PendingObjectiveApproved>
{
    public async Task HandleAsync(PendingObjectiveApproved @event, CancellationToken ct)
    {
        if (await db.OwnTextObjectives.AnyAsync(o => o.Id == @event.PendingObjectiveId, ct))
        {
            return;
        }

        if (!await db.Definitions.AnyAsync(d => d.Id == @event.SkillItemId && d.Type == CatalogDefinitions.SkillItem, ct))
        {
            throw new InvalidOperationException($"Pending objective {@event.PendingObjectiveId} was handed over without a skill item of the catalog.");
        }

        db.OwnTextObjectives.Add(OwnTextObjective.Create(@event.PendingObjectiveId, @event.IepId, @event.SkillItemId,
            (@event.PerformanceAr, @event.PerformanceEn), (@event.ConditionAr, @event.ConditionEn), (@event.CriterionAr, @event.CriterionEn), @event.OccurredAtUtc));
        db.Outbox().Enqueue(new OwnTextWaiting(Guid.CreateVersion7(), clock.GetUtcNow(), @event.PendingObjectiveId));
    }
}

internal sealed class ListOwnTextHandler(CatalogDbContext db) : IQueryHandler<ListOwnTextQuery, PageResponse<OwnTextItem>>
{
    public async Task<Result<PageResponse<OwnTextItem>>> HandleAsync(ListOwnTextQuery query, CancellationToken ct = default)
    {
        IQueryable<OwnTextObjective> waiting = db.OwnTextObjectives.AsNoTracking().Where(o => o.Decision == null);
        (int page, int pageSize) = PageResponse<OwnTextItem>.Normalize(query.Page, query.PageSize);
        int total = await waiting.CountAsync(ct);
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return PageResponse<OwnTextItem>.Empty(page, pageSize, total);
        }

        // A skill item always has a skill area and a domain, and none of the three is deleted while an own text names the item.
        var rows = await (
            from own in waiting
            join item in db.Definitions on own.SkillItemId equals item.Id
            join area in db.Definitions on item.ParentId equals area.Id
            join domain in db.Definitions on area.ParentId equals domain.Id
            orderby own.ApprovedAt, own.Id
            select new { own, item, area, domain }).Skip(skip).Take(pageSize).ToListAsync(ct);
        return new PageResponse<OwnTextItem>(
            [
                .. rows.Select(r => new OwnTextItem(r.own.Id, r.own.IepId, r.own.ApprovedAt, OwnTexts.WordingOf(r.own), new OwnTextSkillItem(
                    r.item.Id, r.item.Code, r.item.NameAr, r.item.NameEn, OwnTexts.TypeOf(r.item),
                    new EntryName(r.area.Id, r.area.Code, r.area.NameAr, r.area.NameEn),
                    new EntryName(r.domain.Id, r.domain.Code, r.domain.NameAr, r.domain.NameEn)))),
            ],
            page, pageSize, total);
    }
}

/// <summary>Carries out the decision. A new objective is created as from the objective form, so it is checked, audited and
/// reviewed the same; the IEP is not told, because nothing changes there.</summary>
internal sealed class DecideOwnTextHandler(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<DecideOwnTextCommand, OwnTextDecided>
{
    public async Task<Result<OwnTextDecided>> HandleAsync(DecideOwnTextCommand command, CancellationToken ct = default)
    {
        OwnTextDecisionInput input = command.Input;
        OwnTextDecision decision = OwnTexts.DecisionOf(input.Decision)!.Value;
        if (await db.OwnTextObjectives.FirstOrDefaultAsync(o => o.Id == command.Id, ct) is not { } own)
        {
            return CatalogErrors.OwnTextNotFound;
        }

        // Before an objective is made for it.
        if (own.Decision is not null)
        {
            return CatalogErrors.OwnTextAlreadyDecided;
        }

        Guid? objectiveId = null;
        if (decision != OwnTextDecision.KeepOnIepOnly)
        {
            ObjectiveWording? wording = decision == OwnTextDecision.AddAsIs ? OwnTexts.WordingOf(own) : input.Wording;
            Result<DefinitionDetails> added = await engine.CreateAsync(CatalogDefinitions.Objective, await ObjectiveAsync(own, input.GoalId, wording, ct), ct);
            if (added.IsFailure)
            {
                return added.Error is ValidationError invalid
                    ? new ValidationError([.. invalid.Errors.Select(e => e with { Field = FieldOf(e.Field) })])
                    : added.Error;
            }

            objectiveId = added.Value!.Id;
        }

        Result decided = own.Decide(decision, objectiveId, clock.GetUtcNow(), user.UserId);
        if (decided.IsFailure)
        {
            return decided.Error;
        }

        await db.SaveChangesAsync(ct);
        return new OwnTextDecided(objectiveId);
    }

    /// <summary>With the catalog's defaults, except that one for a quantity item is a quantity: nobody chose a measurement
    /// type here, and a rating would not have the item's own target.</summary>
    private async Task<DefinitionInput> ObjectiveAsync(OwnTextObjective own, Guid? goalId, ObjectiveWording? wording, CancellationToken ct)
    {
        ReferenceDefinition skillItem = await db.Definitions.AsNoTracking().FirstAsync(d => d.Id == own.SkillItemId, ct);
        return new DefinitionInput
        {
            Code = GeneratedCode.For(GeneratedCode.OwnText, own.Id),
            ParentId = goalId,
            NameAr = wording?.Performance?.Ar,
            NameEn = wording?.Performance?.En,
            Attributes = new JsonObject
            {
                [A.Condition] = Json(wording?.Condition),
                [A.Criterion] = Json(wording?.Criterion),
                [A.MeasurementType] = OwnTexts.TypeOf(skillItem) == CatalogDefinitions.QuantityType ? CatalogDefinitions.QuantityType : CatalogDefinitions.RatingType,
            },
            Links = new Dictionary<string, IReadOnlyList<Guid>> { [CatalogDefinitions.SkillItemLinks] = [own.SkillItemId] },
        };
    }

    private static JsonObject Json(LocalizedText? text) => new() { ["ar"] = text?.Ar, ["en"] = text?.En };

    /// <summary>The objective form's field names, as this decision names them.</summary>
    private static string FieldOf(string field) => field switch
    {
        "parentId" => "goalId",
        "nameAr" => "wording.performance.ar",
        "nameEn" => "wording.performance.en",
        _ => field.Replace("attributes.", "wording.", StringComparison.Ordinal),
    };
}

internal static class OwnTexts
{
    /// <summary>Null when it is none of the three.</summary>
    public static OwnTextDecision? DecisionOf(string? text) => Enum.TryParse(text, true, out OwnTextDecision decision) && Enum.IsDefined(decision) ? decision : null;

    public static ObjectiveWording WordingOf(OwnTextObjective own) =>
        new(new(own.PerformanceAr, own.PerformanceEn), new(own.ConditionAr, own.ConditionEn), new(own.CriterionAr, own.CriterionEn));

    public static string TypeOf(ReferenceDefinition skillItem) => DefinitionAttributes.Parse(skillItem.Attributes)[A.Type]!.GetValue<string>();
}
