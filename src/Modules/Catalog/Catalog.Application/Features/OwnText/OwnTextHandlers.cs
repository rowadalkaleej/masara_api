using System.Text.Json.Nodes;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.OwnText;
using Catalog.Domain.OwnText;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.OwnText;

/// <summary>Puts an approved Pending objective in the waiting list, once: told again, before or after the decision, it does
/// nothing.</summary>
internal sealed class PendingObjectiveApprovedHandler(CatalogDbContext db) : IIntegrationEventHandler<PendingObjectiveApproved>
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

        ObjectiveWording wording = @event.Wording;
        db.OwnTextObjectives.Add(OwnTextObjective.Create(@event.PendingObjectiveId, @event.IepId, @event.SkillItemId,
            Parts(wording.Performance), Parts(wording.Condition), Parts(wording.Criterion), @event.OccurredAtUtc));
        await db.SaveChangesAsync(ct);
    }

    private static (string? Ar, string? En) Parts(LocalizedText? text) => (text?.Ar, text?.En);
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

        // A skill item always has a skill area and a domain, and none of the three is ever deleted.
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
        if (!Enum.TryParse(input.Decision, true, out OwnTextDecision decision) || !Enum.IsDefined(decision))
        {
            return new ValidationError([new("decision", "validation.invalid", $"One of: {string.Join(", ", Enum.GetNames<OwnTextDecision>())}.")]);
        }

        if (decision == OwnTextDecision.KeepOnIepOnly && input.GoalId is not null)
        {
            return new ValidationError([new("goalId", "validation.not_allowed", "Nothing is added to the catalog, so there is no goal to choose.")]);
        }

        if (decision != OwnTextDecision.EditAndAdd && input.Wording is not null)
        {
            return new ValidationError([new("wording", "validation.not_allowed", "Only an edited text has another wording.")]);
        }

        if (await db.OwnTextObjectives.FirstOrDefaultAsync(o => o.Id == command.Id, ct) is not { } own)
        {
            return Error.NotFound("catalog.own_text.not_found", "The own text was not found.");
        }

        if (own.Decision is not null)
        {
            return Error.Conflict("catalog.own_text.already_decided", "This own text was decided already.");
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

        own.Decide(decision, objectiveId, clock.GetUtcNow(), user.UserId);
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
            Code = $"OWN-{own.Id:N}"[..ReferenceDefinition.CodeMaxLength],
            ParentId = goalId,
            NameAr = wording?.Performance?.Ar,
            NameEn = wording?.Performance?.En,
            Attributes = new JsonObject
            {
                ["condition"] = Json(wording?.Condition),
                ["criterion"] = Json(wording?.Criterion),
                ["measurementType"] = OwnTexts.TypeOf(skillItem) == CatalogDefinitions.QuantityType ? CatalogDefinitions.QuantityType : CatalogDefinitions.RatingType,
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
    public static ObjectiveWording WordingOf(OwnTextObjective own) =>
        new(new(own.PerformanceAr, own.PerformanceEn), new(own.ConditionAr, own.ConditionEn), new(own.CriterionAr, own.CriterionEn));

    public static string TypeOf(ReferenceDefinition skillItem) => DefinitionAttributes.Parse(skillItem.Attributes)["type"]!.GetValue<string>();
}
