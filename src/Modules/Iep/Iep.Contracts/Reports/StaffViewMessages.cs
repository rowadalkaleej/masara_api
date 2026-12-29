using Iep.Contracts.Ieps;

namespace Iep.Contracts.Reports;

// What the staff read with a report beside what the guardians do (glossary: Staff view). It is as things are now, also of a published report.

/// <summary>What waits for a Supervisor. That the data of a published report changed is said by the report itself.</summary>
/// <param name="Mastery">The objectives of the IEP that are Rule met.</param>
/// <param name="SessionChanges">The proposed changes of sessions that are, or would be, held in the period, the oldest first.</param>
/// <param name="FileRemovals">The proposals to remove a file of a session of the period, in the same order.</param>
/// <param name="IepVersion">For the commands on the objectives.</param>
public sealed record ReportDecisions(
    IReadOnlyList<ReportMastery> Mastery, IReadOnlyList<ReportSessionChange> SessionChanges, IReadOnlyList<ReportFileRemoval> FileRemovals, uint IepVersion);

public sealed record ReportMastery(Guid ObjectiveId, IepText Performance);

/// <param name="Kind">Of the file, as on <see cref="IepSessionFile"/>.</param>
public sealed record ReportFileRemoval(Guid RemovalId, ReportSession Session, string FileName, string Kind, IepPerson By, DateTimeOffset At, string Reason);

/// <param name="Before">What counts until somebody decides. <paramref name="After"/> is what was proposed.</param>
public sealed record ReportSessionChange(
    Guid ChangeId, ReportSession Session, IepPerson By, DateTimeOffset At, string Reason, IepKeptRecord Before, IepKeptRecord After);

/// <summary>What there is to know. Nobody has to decide about it.</summary>
/// <param name="Flags">The open flags of the objectives that the report is about, also those that somebody answered.</param>
/// <param name="Sessions">Those of the period that are not finished or were entered late, by day. Each is there once.</param>
public sealed record ReportInformation(IReadOnlyList<ReportFlag> Flags, IReadOnlyList<ReportSession> Sessions);

/// <param name="Kind"><c>NoImprovement</c> or <c>NoSession</c>.</param>
/// <param name="Since">The day in the branch.</param>
public sealed record ReportFlag(Guid ObjectiveId, IepText Performance, string Kind, DateOnly Since);

/// <param name="HeldDate">Null while nobody said it, and of a Draft that the caller may not read.</param>
/// <param name="Status"><c>Draft</c>, <c>Incomplete</c> or <c>Complete</c>.</param>
/// <param name="Version">For the commands on the session.</param>
public sealed record ReportSession(
    Guid Id, IepEntry Service, int Number, DateOnly? PlannedDate, DateOnly? HeldDate, string Status, bool IsEnteredLate, uint Version);
