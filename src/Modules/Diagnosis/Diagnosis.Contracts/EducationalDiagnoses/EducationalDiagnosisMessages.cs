using BuildingBlocks.Messaging;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;

namespace Diagnosis.Contracts.EducationalDiagnoses;

/// <summary>The guardian's paper consent as the Supervisor filed it. Nothing in the platform checks it.</summary>
public sealed record ConsentOnFileItem(
    Guid Id, DateOnly ConsentDate, string FileName, string ContentType, long SizeBytes, DiagnosisActor RecordedBy, DateTimeOffset RecordedAt);

/// <summary>A consent that a later one replaced.</summary>
public sealed record EarlierConsentItem(ConsentOnFileItem Consent, DateTimeOffset ReplacedAt);

/// <summary>What a Supervisor recorded when they approved. <see cref="Degree"/>: <c>Mild</c>, <c>Moderate</c>, <c>Severe</c>,
/// <c>Profound</c> or null. <see cref="Outcome"/>: <c>Eligible</c>, <c>NotEligible</c> or <c>UnderObservation</c>, the only one
/// with a <see cref="ReviewDate"/>.</summary>
public sealed record DiagnosisResult(
    CatalogName Category, string? Degree, string? Recommendations, string Outcome, DateOnly? ReviewDate, DiagnosisActor ApprovedBy, DateTimeOffset ApprovedAt);

/// <summary><see cref="Purpose"/>: <c>FirstDiagnosis</c>, which a referral started, or <c>ReDiagnosis</c>, which started from
/// the approved <see cref="PreviousDiagnosisId"/>, with or without a <see cref="ReferralId"/>. <see cref="State"/>: <c>InProgress</c>, <c>Submitted</c> while every
/// section is signed, <c>Approved</c> or <c>Cancelled</c>. <see cref="TellGuardian"/> is null until the Supervisor has chosen.
/// <see cref="Version"/> is the <c>If-Match</c> token; saving the consent and picking a section change it too.
/// <see cref="CanEdit"/>: the caller is a Supervisor of the student and the diagnosis is neither approved nor cancelled.
/// <see cref="CanApprove"/>: the caller is a Supervisor and it is Submitted. <see cref="Result"/>: once it is Approved.
/// <see cref="WeakPointLine"/>: the one in force, that of the school unless <see cref="IsLineOverridden"/>.
/// <see cref="Sections"/>: in the order they were picked. <see cref="NewlyLinked"/>: for a Supervisor while it is In progress or
/// Submitted; null when there is nothing to add. <see cref="IsHiddenFromGuardian"/> hides its sections too, whatever they
/// say themselves; <see cref="CanHide"/>: the caller is a Supervisor, in whatever state it is.
/// <see cref="EarlierConsents"/>: the newest first, for a Supervisor in whatever state it is; null for anyone else, who may not
/// open them and does not read who opened a consent file.</summary>
public sealed record EducationalDiagnosisItem(
    Guid Id,
    DiagnosisStudent Student,
    string Purpose,
    string State,
    Guid? ReferralId,
    Guid? PreviousDiagnosisId,
    DiagnosisActor StartedBy,
    DateTimeOffset StartedAt,
    ConsentOnFileItem? Consent,
    IReadOnlyList<EarlierConsentItem>? EarlierConsents,
    bool? TellGuardian,
    DiagnosisActor? TellGuardianBy,
    DateTimeOffset? TellGuardianAt,
    DateTimeOffset? SubmittedAt,
    DiagnosisActor? CancelledBy,
    DateTimeOffset? CancelledAt,
    string? CancelReason,
    int WeakPointLine,
    bool IsLineOverridden,
    IReadOnlyList<SectionSummary> Sections,
    bool CanEdit,
    bool CanApprove,
    DiagnosisResult? Result,
    NewlyLinked? NewlyLinked,
    bool IsHiddenFromGuardian,
    bool CanHide,
    uint Version);

public sealed record EducationalDiagnosisSummary(Guid Id, string Purpose, string State, DateTimeOffset StartedAt, DiagnosisActor StartedBy);

/// <summary>A file opened for reading; the endpoint disposes the stream.</summary>
public sealed record ConsentFile(Stream Content, string ContentType, string FileName);

public sealed record GetEducationalDiagnosisQuery(Guid Id) : IQuery<EducationalDiagnosisItem>;

/// <summary>Every educational diagnosis of the student, the newest first.</summary>
public sealed record ListEducationalDiagnosesQuery(Guid StudentId) : IQuery<IReadOnlyList<EducationalDiagnosisSummary>>;

/// <summary>Saves the consent on file. One that is there is replaced and stays as history.</summary>
public sealed record SaveConsentCommand(Guid Id, DateOnly? ConsentDate, string? FileName, byte[] Content, uint? ExpectedVersion) : ICommand<EducationalDiagnosisItem>
{
    public const int MaxBytes = 10 * 1024 * 1024;
}

/// <summary>A command, because each opening is logged.</summary>
public sealed record OpenConsentFileCommand(Guid Id, Guid ConsentId) : ICommand<ConsentFile>;

/// <summary>Who opened the file of this consent, the newest first. For Supervisors.</summary>
public sealed record ListConsentOpeningsQuery(Guid Id, Guid ConsentId) : IQuery<IReadOnlyList<MedicalFileOpeningItem>>;

public sealed record ChooseTellGuardianCommand(Guid Id, bool? TellGuardian, uint? ExpectedVersion) : ICommand<EducationalDiagnosisItem>;

/// <param name="Line">From 0 to 10, as it was sent; null goes back to the line of the school.</param>
public sealed record SetWeakPointLineCommand(Guid Id, decimal? Line, uint? ExpectedVersion) : ICommand<EducationalDiagnosisItem>;

/// <summary>Final: nothing in the diagnosis changes after it, and the student can be given a new one.</summary>
public sealed record CancelEducationalDiagnosisCommand(Guid Id, string? Reason, uint? ExpectedVersion) : ICommand<EducationalDiagnosisItem>;
