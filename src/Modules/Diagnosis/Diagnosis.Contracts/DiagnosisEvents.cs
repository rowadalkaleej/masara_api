using BuildingBlocks.Events;

namespace Diagnosis.Contracts;

// Outbox events of the Diagnosis module; the Notifications module turns them into messages. They carry ids only: the
// report, the reason and every other text stay in this module.

/// <summary>A referral was sent and waits for a Supervisor.</summary>
public sealed record ReferralSubmitted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReferralId, Guid StudentId) : IIntegrationEvent;

public sealed record ReferralAccepted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReferralId, Guid StudentId, Guid SentBy) : IIntegrationEvent;

public sealed record ReferralDeclined(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReferralId, Guid StudentId, Guid SentBy) : IIntegrationEvent;

/// <summary>The date the report of a medical diagnosis was expected on has come, and the report has not. Raised once for each
/// date.</summary>
public sealed record ReportExpectedDateReached(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid MedicalDiagnosisId, Guid StudentId) : IIntegrationEvent;

/// <summary>A guardian uploaded a report, and it waits for a Supervisor.</summary>
public sealed record GuardianReportUploaded(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid UploadId, Guid StudentId, Guid UploadedBy) : IIntegrationEvent;

/// <summary>A Supervisor accepted the report a guardian uploaded.</summary>
public sealed record GuardianReportAccepted(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid UploadId, Guid StudentId, Guid UploadedBy) : IIntegrationEvent;

/// <summary>The Supervisor chose to tell the guardian that an educational diagnosis has started. Raised only on "yes",
/// once per diagnosis.</summary>
public sealed record GuardianToldOfEducationalDiagnosis(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId) : IIntegrationEvent;