using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

// ---- before the activation

/// <summary>The end of a term of the current academic year, to choose as the end date.</summary>
public sealed record IepTermEnd(Guid TermId, string NameAr, string NameEn, DateOnly EndDate);

/// <summary>An optional part that the IEP does without, or that the student is no longer Eligible. It blocks nothing.</summary>
/// <param name="Kind"><c>NoAccommodation</c>, <c>NoSupportService</c>, <c>NoConsultation</c> when the settings require one, which is logged
/// on an Active IEP only, <c>UncoveredSpecialization</c>, or <c>NoLongerEligible</c> when the last approved diagnosis of the student does not
/// say Eligible.</param>
/// <param name="Specialization">Only of <c>UncoveredSpecialization</c>: the required one that no care team member with access holds.</param>
/// <param name="Diagnosis">Only of <c>NoLongerEligible</c>: that last one.</param>
public sealed record IepActivationWarning(string Kind, IepEntry? Specialization = null, IepLastDiagnosis? Diagnosis = null);

/// <param name="Id">Of the educational diagnosis.</param>
/// <param name="Outcome"><c>NotEligible</c> or <c>UnderObservation</c>.</param>
public sealed record IepLastDiagnosis(Guid Id, string Outcome);

/// <summary>What a Supervisor sees before they activate a Draft IEP, as things are now.</summary>
/// <param name="StartDate">Today in the branch of the student.</param>
/// <param name="EndDate">What the length in the settings gives, and what an activation without an end date takes. Null when that is the end
/// of the academic year, and no year is current or it is over: then the request has to name one.</param>
/// <param name="TermEnds">Of the current academic year, those that are not past.</param>
/// <param name="Missing">Everything that stands in the way: <c>StudentLeft</c> when the student is neither an applicant nor enrolled, which has a
/// refusal of its own, <c>Placement</c>, <c>ApprovedObjective</c> (with a responsible person who has
/// access), <c>SessionService</c> (that still runs, with a provider who has access), and the names of the sections that the settings
/// require and that have no entry.</param>
/// <param name="ActiveIepId">The Active IEP of the student, which the activation has to name; null when there is none.</param>
/// <param name="GuardianSees">The parts selected for the guardian before anybody confirms, from the settings.</param>
/// <param name="Ends">What the activation does to that IEP; null when there is none.</param>
public sealed record IepActivation(
    DateOnly StartDate,
    DateOnly? EndDate,
    IReadOnlyList<IepTermEnd> TermEnds,
    IReadOnlyList<string> Missing,
    IReadOnlyList<IepActivationWarning> Warnings,
    Guid? ActiveIepId,
    IReadOnlyList<string> GuardianSees,
    IepToEnd? Ends);

/// <summary>The Active IEP that is Completed when the next one is activated.</summary>
/// <param name="Rejected">What waits for a Supervisor on it: the system rejects it, because the IEP ends.</param>
/// <param name="Unfinished">What else nobody has finished. It stays as it is.</param>
public sealed record IepToEnd(Guid Id, DateOnly StartDate, DateOnly EndDate, IReadOnlyList<IepUnfinished> Rejected, IReadOnlyList<IepUnfinished> Unfinished);

/// <summary>For who may activate the IEP, while it is a Draft.</summary>
public sealed record GetIepActivationQuery(Guid Id) : IQuery<IepActivation>;

// ---- the activation, and what the guardian sees

/// <summary>Makes a Draft IEP the Active one of its student, from today.</summary>
/// <param name="EndDate">Null for the one that the length gives.</param>
/// <param name="GuardianSees">The parts that the Supervisor confirmed for the guardian. None: the guardian sees nothing.</param>
/// <param name="EndsIepId">The Active IEP that the Supervisor confirmed to complete with it. Without it, or with another one, the activation is
/// refused while the student has an Active IEP. When the one it names has ended meanwhile, there is nothing left to complete.</param>
public sealed record ActivateIepCommand(Guid Id, DateOnly? EndDate, IReadOnlyList<string>? GuardianSees, Guid? EndsIepId, uint? ExpectedVersion)
    : ICommand<IepItem>;

/// <summary>What the guardian sees of an IEP that was activated.</summary>
/// <param name="Parts">The names of the parts, as the settings of the IEP have them.</param>
/// <param name="ConfirmedBy">The last time.</param>
/// <param name="CanChange">The caller changes it, also on an IEP that ended.</param>
/// <param name="IsCancelledShown">Only of a Cancelled IEP, which the guardian does not see until a Supervisor shows it; null for the
/// others.</param>
public sealed record IepGuardianView(
    IReadOnlyList<string> Parts, IepPerson ConfirmedBy, DateTimeOffset ConfirmedAt, bool CanChange, bool? IsCancelledShown);

/// <summary>Changes the choices on an IEP that was activated, also when it ended since.</summary>
/// <param name="GuardianSees">All of them, as they are from now on.</param>
public sealed record ChangeGuardianViewCommand(Guid Id, IReadOnlyList<string>? GuardianSees, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- the team meeting

/// <param name="RecordedBy">Who recorded it first. The history says who corrected it.</param>
/// <param name="SignedCopy">Null without one.</param>
/// <param name="EarlierCopies">Those that were replaced, the newest first, for a Supervisor; null for anyone else, who may not open
/// them.</param>
public sealed record IepTeamMeetingItem(
    DateOnly HeldOn, string Attendees, IepPerson RecordedBy, DateTimeOffset RecordedAt, IepFileItem? SignedCopy,
    IReadOnlyList<IepFileItem>? EarlierCopies);

/// <summary>Records the one team meeting of a Draft or Active IEP, or corrects it.</summary>
public sealed record RecordTeamMeetingCommand(Guid Id, DateOnly? HeldOn, string? Attendees, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Attaches the signed copy to the recorded meeting. One that is there is replaced and stays as history.</summary>
public sealed record AttachMeetingCopyCommand(Guid Id, string? FileName, byte[] Content, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>A command, because each opening is logged.</summary>
public sealed record OpenMeetingCopyCommand(Guid Id, Guid MeetingCopyId) : ICommand<IepFileContent>;

/// <summary>Who opened this file, the newest first. For Supervisors.</summary>
public sealed record ListMeetingCopyOpeningsQuery(Guid Id, Guid MeetingCopyId) : IQuery<IReadOnlyList<IepFileOpeningItem>>;
