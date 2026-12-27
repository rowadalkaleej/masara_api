using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

// What happens around the record of a session. Each command names the version of the session, and answers with it as GetSessionQuery does.

/// <summary>Why a session was not held.</summary>
/// <param name="Reason"><c>StudentAbsent</c>, <c>StaffAbsent</c>, <c>SchoolClosed</c>, <c>Other</c>, or <c>IepEnded</c>: the IEP ended while it was
/// Planned.</param>
/// <param name="Text">Only of <c>Other</c>.</param>
/// <param name="By">Null of <c>IepEnded</c>.</param>
public sealed record IepSessionNotHeld(string Reason, string? Text, IepPerson? By, DateTimeOffset At);

/// <summary>A result as it was at the change, with the measure that the objective had.</summary>
/// <param name="Performance">Of the objective.</param>
/// <param name="Unit">Only of a quantity.</param>
public sealed record IepKeptResult(Guid ObjectiveId, IepText Performance, string MeasurementType, IepText? Unit, IepSessionResult Result);

/// <summary>The whole record of a session before or after a change.</summary>
/// <param name="Results">Of the objectives that were worked on.</param>
public sealed record IepKeptRecord(
    DateOnly? HeldDate, int? ActualMinutes, string? SessionNote, string? InternalNote, IReadOnlyList<IepKeptResult> Results);

/// <summary>A change of a Complete session, whatever became of it.</summary>
/// <param name="Status"><c>Waiting</c>: somebody proposed it, and <paramref name="Before"/> counts. <c>Accepted</c> or <c>Rejected</c> by a Supervisor.
/// <c>Applied</c>: a Supervisor made it.</param>
/// <param name="By">Who proposed or made it.</param>
/// <param name="DecidedBy">Null while it waits, when a Supervisor made it, and when the system rejected it.</param>
/// <param name="RejectReason">Null when the system rejected it.</param>
/// <param name="RejectCode"><c>IepEnded</c> when the system did, else null.</param>
public sealed record IepSessionChange(
    Guid Id, string Status, IepPerson By, DateTimeOffset At, string Reason, IepKeptRecord Before, IepKeptRecord After, IepPerson? DecidedBy,
    DateTimeOffset? DecidedAt, string? RejectReason, string? RejectCode);

/// <summary>Marks a Planned session of an Active IEP as Not held. For who may record it.</summary>
/// <param name="Reason"><c>StudentAbsent</c>, <c>StaffAbsent</c>, <c>SchoolClosed</c> or <c>Other</c>.</param>
/// <param name="Text">What <c>Other</c> needs, and no other reason takes.</param>
/// <param name="ExpectedVersion">That of the session, as in each of these.</param>
public sealed record MarkSessionNotHeldCommand(Guid SessionId, string? Reason, string? Text, uint? ExpectedVersion) : ICommand<IepSessionRecord>;

/// <summary>Makes a session that somebody marked as Not held Planned again. For the same people.</summary>
public sealed record SetSessionBackCommand(Guid SessionId, uint? ExpectedVersion) : ICommand<IepSessionRecord>;

/// <summary>Names who holds a Planned session in place of its provider. For who may change the IEP.</summary>
/// <param name="UserId">A care team member with access; null for nobody.</param>
public sealed record SetSubstituteCommand(Guid SessionId, Guid? UserId, uint? ExpectedVersion) : ICommand<IepSessionRecord>;

/// <summary>Changes a Complete session. By who may change the IEP it counts at once, and by who else holds the session it waits for them.</summary>
/// <param name="Record">All of it, as in <see cref="RecordSessionCommand"/>.</param>
public sealed record ChangeSessionCommand(Guid SessionId, SessionRecordValues? Record, string? Reason, uint? ExpectedVersion)
    : ICommand<IepSessionRecord>, ISessionRecordCommand;

/// <summary>What was proposed counts from now on. For who may change the IEP, like the next one.</summary>
public sealed record AcceptSessionChangeCommand(Guid SessionId, Guid ChangeId, uint? ExpectedVersion) : ICommand<IepSessionRecord>;

/// <summary>The session stays as it is.</summary>
public sealed record RejectSessionChangeCommand(Guid SessionId, Guid ChangeId, string? Reason, uint? ExpectedVersion) : ICommand<IepSessionRecord>;

/// <summary>Hides one session from the guardians, or shows it again. They read it only while the IEP shows them its sessions. For who may change the IEP,
/// also once it ended.</summary>
public sealed record SetSessionGuardianViewCommand(Guid SessionId, bool? IsHidden, uint? ExpectedVersion) : ICommand<IepSessionRecord>;
