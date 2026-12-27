using BuildingBlocks.Events;

namespace Diagnosis.Contracts;

// Outbox events of the Diagnosis module; the Notifications module turns them into messages, except CareTeamMemberLeft, which
// is for the Conversations and Iep modules. They carry ids only: the report, the reason and every other text stay in this module.

/// <summary>A referral was sent and waits for a Supervisor.</summary>
public sealed record ReferralSubmitted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReferralId, Guid StudentId, Guid SentBy) : IIntegrationEvent;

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
/// once per diagnosis, also when it is hidden from the guardian: that is asked of
/// <see cref="GuardianView.IGuardianVisibility"/>.</summary>
public sealed record GuardianToldOfEducationalDiagnosis(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId) : IIntegrationEvent;

/// <summary>A diagnosis section was given to someone other than the one who gave it.</summary>
public sealed record SectionAssigned(Guid EventId, DateTimeOffset OccurredAtUtc, Guid SectionId, Guid StudentId, Guid AssigneeId) : IIntegrationEvent;

/// <summary>A signed section was sent back. Raised once for each one to tell, who may still fill it: the one who signed it and
/// its assignee, never the one who sent it back. The reason is asked of <see cref="Sections.ISectionReturnReasons"/>.</summary>
public sealed record SectionReturned(Guid EventId, DateTimeOffset OccurredAtUtc, Guid SectionId, Guid StudentId, Guid ToldTo) : IIntegrationEvent;

/// <summary>A returned section was signed again, by someone other than the one who returned it, and that one still reads it.
/// Raised once for each return.</summary>
/// <param name="ToldTo">The one who returned it.</param>
/// <param name="SubmittedDiagnosisId">The diagnosis, when this signature was the last one and submitted it
/// (<see cref="EducationalDiagnosisSubmitted"/>); otherwise null.</param>
public sealed record SectionSignedAgain(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid SectionId, Guid StudentId, Guid ToldTo, Guid? SubmittedDiagnosisId) : IIntegrationEvent;

/// <summary>Every section is signed. <see cref="By"/> signed the last one.</summary>
public sealed record EducationalDiagnosisSubmitted(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>A Supervisor approved the diagnosis, with whatever outcome; it never changes again. What was approved is asked of
/// <see cref="EducationalDiagnoses.IApprovedDiagnosisDirectory"/>.</summary>
/// <param name="Purpose"><c>FirstDiagnosis</c> or <c>ReDiagnosis</c>.</param>
/// <param name="Outcome"><c>Eligible</c>, <c>NotEligible</c> or <c>UnderObservation</c>.</param>
public sealed record EducationalDiagnosisApproved(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId, string Purpose, string Outcome, Guid ApprovedBy) : IIntegrationEvent;

/// <summary>A Supervisor showed the guardians a part that was hidden from them, and nothing else hides it. Whether they still see
/// it is asked of <see cref="GuardianView.IGuardianVisibility"/>. <see cref="By"/> showed it.</summary>
/// <param name="PartId">A medical diagnosis, a medical file, an educational diagnosis or a section.</param>
/// <param name="EducationalDiagnosisId">The educational diagnosis it is or belongs to; null for the medical ones.</param>
public sealed record HiddenPartShown(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid PartId, Guid StudentId, Guid? EducationalDiagnosisId, Guid By) : IIntegrationEvent;

/// <summary>The guardians are asked something they were not asked before: a Supervisor chose more parent items, or showed a part
/// with chosen ones that nobody answered. Whether anything is still asked is asked of
/// <see cref="GuardianView.IGuardianVisibility"/>. <see cref="By"/> did it.</summary>
public sealed record GuardiansAskedQuestions(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>The review date of an Under observation outcome has come. Raised once.</summary>
public sealed record ReviewDateReached(Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId) : IIntegrationEvent;

/// <summary>The date a re-diagnosis of the student is due on has come, and no diagnosis is In progress or Submitted. Raised once
/// for each date.</summary>
public sealed record ReDiagnosisDue(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId) : IIntegrationEvent;

/// <summary>A medical diagnosis was added for a student whose educational diagnosis is approved, while none is In progress or
/// Submitted. The approved one stays as it is.</summary>
public sealed record MedicalDiagnosisAddedAfterApproval(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EducationalDiagnosisId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> took someone off the care team who was to fill a section of the student that is not signed.</summary>
public sealed record SectionsLeftToReassign(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> took <see cref="UserId"/> off the student's care team. Not raised when a member only loses the
/// access, by no longer working in the student's branch: they are still on the care team.</summary>
public sealed record CareTeamMemberLeft(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid UserId, Guid By) : IIntegrationEvent;

/// <summary>Something about the student may not wait for the Supervisors any more: somebody dealt with it. What still waits is
/// asked of <see cref="SupervisorWork.ISupervisorWork"/>. Raised also when nothing was waiting, and each time someone joins the care team:
/// the Iep module goes by that.</summary>
public sealed record SupervisorWorkChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId) : IIntegrationEvent;
