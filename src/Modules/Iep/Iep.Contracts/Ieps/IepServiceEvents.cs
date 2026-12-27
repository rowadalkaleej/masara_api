using BuildingBlocks.Events;

namespace Iep.Contracts.Ieps;

/// <summary>A service became part of the IEP. In this and the next events <see cref="ServiceId"/> is the service of the IEP and not
/// the entry of the catalog, and <see cref="IsSessionService"/> is false for a support service, which has no sessions.</summary>
public sealed record IepServiceAdded(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ServiceId, bool IsSessionService, Guid By) : IIntegrationEvent;

/// <summary>Something else than its provider changed, its end date and its total included.</summary>
public sealed record IepServiceChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ServiceId, bool IsSessionService, Guid By) : IIntegrationEvent;

/// <summary>A Supervisor ended the service. <see cref="EndDate"/> is its last day, which can be in the future.</summary>
public sealed record IepServiceEnded(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ServiceId, bool IsSessionService, DateOnly EndDate, Guid By) : IIntegrationEvent;

/// <summary>A session service got another provider.</summary>
public sealed record IepServiceProviderChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ServiceId, Guid PreviousProviderId, Guid ProviderId, Guid By) : IIntegrationEvent;

/// <summary>An accommodation was added, changed or removed, or a suggested one approved. <see cref="IsActive"/>: the IEP was Active then, and
/// not a Draft.</summary>
public sealed record IepAccommodationsChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid By, bool IsActive) : IIntegrationEvent;

/// <summary>The IEP got a placement, or another one.</summary>
public sealed record IepPlacementChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>What an optional section says changed, or whether it is on the IEP. <see cref="Section"/>: <c>BehaviourPlan</c>,
/// <c>TransitionPlan</c> or <c>FamilyRole</c>. Never raised for the consultation, which is for staff only.</summary>
public sealed record IepSectionChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, string Section, Guid By) : IIntegrationEvent;

/// <summary>Something was suggested for the IEP and waits for a Supervisor.</summary>
public sealed record IepSuggestionMade(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SuggestionId, Guid By) : IIntegrationEvent;

/// <summary>A Supervisor rejected it. An approval is an edit of the IEP: <see cref="IepEdited"/>.</summary>
public sealed record IepSuggestionRejected(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SuggestionId, Guid By) : IIntegrationEvent;
