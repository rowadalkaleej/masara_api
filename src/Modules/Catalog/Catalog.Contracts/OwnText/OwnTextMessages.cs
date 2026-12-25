using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.OwnText;

/// <summary>
/// A Supervisor approved a Pending objective on an IEP. The module that owns the approval enqueues it on its outbox in the
/// approval's own transaction, and never for one that is not approved. The Catalog puts it in the list of own text waiting
/// for a decision, once, however often it is told. It answers nothing: the objective stays usable on its IEP.
/// </summary>
/// <param name="PendingObjectiveId">Names the text in the list and in the decision.</param>
/// <param name="SkillItemId">The skill item of the weak point the objective was written for.</param>
/// <param name="PerformanceAr">What the student does. Each text may be written in one language only.</param>
/// <param name="ConditionAr">In which condition.</param>
/// <param name="CriterionAr">How well.</param>
public sealed record PendingObjectiveApproved(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    Guid PendingObjectiveId,
    Guid IepId,
    Guid SkillItemId,
    string? PerformanceAr,
    string? PerformanceEn,
    string? ConditionAr,
    string? ConditionEn,
    string? CriterionAr,
    string? CriterionEn) : IIntegrationEvent;

/// <summary>An own text came into the waiting list: once for each. It says nothing about the student or the wording, because
/// whoever decides reads them in the list.</summary>
public sealed record OwnTextWaiting(Guid EventId, DateTimeOffset OccurredAtUtc, Guid OwnTextId) : IIntegrationEvent;

/// <summary>What the student does, in which condition, and how well.</summary>
public sealed record ObjectiveWording(LocalizedText? Performance, LocalizedText? Condition, LocalizedText? Criterion);

/// <summary>The own text waiting for a decision, the longest waiting first.</summary>
public sealed record ListOwnTextQuery(int Page, int PageSize) : IQuery<PageResponse<OwnTextItem>>;

public sealed record OwnTextItem(Guid Id, Guid IepId, DateTimeOffset ApprovedAt, ObjectiveWording Wording, OwnTextSkillItem SkillItem);

/// <summary>With its domain, to pick a goal of the same domain.</summary>
public sealed record OwnTextSkillItem(Guid Id, string Code, string NameAr, string NameEn, string Type, EntryName SkillArea, EntryName Domain);

/// <summary>
/// Whether an own text joins the catalog: <c>AddAsIs</c>, <c>EditAndAdd</c> or <c>KeepOnIepOnly</c>. The first two need the
/// goal the new objective sits under, and only the second takes a wording.
/// </summary>
public sealed record DecideOwnTextCommand(Guid Id, OwnTextDecisionInput Input) : ICommand<OwnTextDecided>;

public sealed record OwnTextDecisionInput(string? Decision, Guid? GoalId, ObjectiveWording? Wording);

/// <param name="ObjectiveId">The new catalog objective, or null when nothing was added.</param>
public sealed record OwnTextDecided(Guid? ObjectiveId);
