using BuildingBlocks.Events;

namespace Diagnosis.Contracts;

// Outbox events of the Diagnosis module; the Notifications module turns them into messages. They carry ids only: the
// report, the reason and every other text stay in this module.

/// <summary>A referral was sent and waits for a Supervisor.</summary>
public sealed record ReferralSubmitted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReferralId, Guid StudentId) : IIntegrationEvent;

public sealed record ReferralAccepted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReferralId, Guid StudentId, Guid SentBy) : IIntegrationEvent;

public sealed record ReferralDeclined(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReferralId, Guid StudentId, Guid SentBy) : IIntegrationEvent;

/// <summary>The Supervisor chose to tell the guardian that an educational diagnosis has started. Raised only on "yes",
/// once per diagnosis.</summary>
public sealed record GuardianToldOfEducationalDiagnosis(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId) : IIntegrationEvent;