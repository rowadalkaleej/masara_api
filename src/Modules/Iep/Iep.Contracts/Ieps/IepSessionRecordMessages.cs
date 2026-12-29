using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Iep.Contracts.Ieps;

/// <summary>The result of an objective in a session, in one of three shapes by its measurement type.</summary>
/// <param name="Score">Only of a <c>Rating</c>: 0 to 10.</param>
/// <param name="Quantity">Only of a <c>Quantity</c>, in the unit of the objective.</param>
/// <param name="Correct">Only of a <c>PercentCorrect</c>: how many of the <paramref name="Attempts"/>.</param>
/// <param name="Percentage">Worked out from these two, with at most two decimals.</param>
/// <param name="HelpGiven"><c>NoHelp</c>, <c>Gestural</c>, <c>Verbal</c>, <c>Visual</c>, <c>Modelling</c> or <c>Physical</c>; null when nobody said it,
/// and always of a rating.</param>
public sealed record IepSessionResult(
    int? Score, decimal? Quantity, int? Correct, int? Attempts, decimal? Percentage, string? HelpGiven, string? Note);

/// <summary>An objective on the board of a session.</summary>
/// <param name="MeasurementType"><c>Rating</c>, <c>Quantity</c> or <c>PercentCorrect</c>.</param>
/// <param name="Unit">Only of a quantity, like the direction.</param>
/// <param name="Trials">Only of a percent: how many are planned for a session; null when nobody said.</param>
/// <param name="Status">As on <see cref="IepObjectiveItem"/>.</param>
/// <param name="Responsible">Null when nobody is.</param>
/// <param name="Result">Null when it was not worked on.</param>
/// <param name="CanRecord">The caller can send another result for it now: while the session is recorded, or in a change of a Complete one.</param>
/// <param name="NotRecordedBecause">What is in the way on the objective itself: <c>NotYours</c>, <c>Mastered</c>, <c>BeforeCheck</c> (it waits for its follow-up
/// check, and the session was held before the day of that), <c>Stopped</c> or <c>NoResponsible</c>. All but the first are not in the way of a result that a
/// Complete session has. Null when only the session is in the way.</param>
/// <param name="IsFollowUpCheck">The result is the follow-up check of the objective, or would be when there is none yet.</param>
public sealed record IepSessionObjective(
    Guid ObjectiveId, IepText Performance, IepText Condition, IepText Criterion, string MeasurementType, IepText? Unit, decimal? Target, string? Direction,
    int? Trials, string Status, IepPerson? Responsible, IepSessionResult? Result, bool CanRecord, string? NotRecordedBecause, bool IsFollowUpCheck);

/// <param name="StartDate">The first day that a session can have been held.</param>
/// <param name="Status">As on <see cref="IepSummary"/>.</param>
public sealed record IepOfSession(Guid Id, string Status, DateOnly? StartDate, DateOnly? EndDate);

/// <summary>A session with what is recorded in it. The parts that <see cref="IepSession"/> has too say the same.</summary>
/// <param name="IsContentHidden">It is a Draft that the caller may not read. Then everything from <paramref name="RunningSince"/> to
/// <paramref name="Board"/> is null or empty, as if nothing was recorded, and so is the held date.</param>
/// <param name="RunningSince">Since when it is open: started, and not yet saved for later or signed. Null when it is not.</param>
/// <param name="IsLeftOpenTooLong">It is open for twice its planned length or longer. It no longer counts as running, and is saved as before.</param>
/// <param name="ActualMinutes">How long it really was.</param>
/// <param name="RecordedBy">Who changed the record last.</param>
/// <param name="SignedBy">Null before it is signed.</param>
/// <param name="CompletedBy">Who completed it after it was signed as Incomplete; null when the signature itself made it Complete.</param>
/// <param name="Missing">What it needs to be Complete: <c>Result</c> (no objective has one), <c>HeldDate</c>, <c>ActualMinutes</c>, <c>Answer</c> (one that
/// is missing among the <paramref name="Questions"/>), <c>File</c> (the same of the <paramref name="RequiredFiles"/>). Null when nothing is recorded yet, and
/// when it is hidden.</param>
/// <param name="Board">Every objective that the caller may record in this session, or name in a change of it now, and each one that has a result in it.</param>
/// <param name="Questions">Of the session forms, in the order in which they are asked. Of a Complete one those that were answered. Empty when it is hidden, like
/// the next three.</param>
/// <param name="RequiredFiles">Until it is Complete.</param>
/// <param name="Files">The oldest first.</param>
/// <param name="FileRemovals">Since it was signed, the newest first.</param>
/// <param name="AreFilesOfGroup">It was held in a group, so no guardian is ever shown a file of it. Said only to who could show one.</param>
/// <param name="CanAddFile">The caller adds a file now.</param>
/// <param name="CanRequireFile">The caller requires a file in it now.</param>
/// <param name="CanUndoStart">It is a Draft without a result, an answer, a file or a note.</param>
/// <param name="CanRecord">The caller saves the record.</param>
/// <param name="CanSign">The caller signs it: it is a Draft. Something can still be missing.</param>
/// <param name="CanComplete">The caller saves and completes it: it is Incomplete. Something can still be missing.</param>
/// <param name="Changes">Every change since it was Complete, the newest first, those that were rejected too.</param>
/// <param name="Version">Of the session. It moves with every change of the record, and with each proposal and decision.</param>
public sealed record IepSessionRecord(
    Guid Id,
    IepStudent Student,
    IepOfSession Iep,
    Guid SessionServiceId,
    IepEntry Service,
    int Number,
    int? Total,
    IepPerson Provider,
    IepPerson? Substitute,
    int Minutes,
    DateOnly? PlannedDate,
    DateOnly? HeldDate,
    string Status,
    string Priority,
    IepSessionNotHeld? NotHeld,
    bool IsEnteredLate,
    bool NeedsRecording,
    bool IsUnfinished,
    bool HasWaitingChange,
    bool IsHiddenFromGuardian,
    bool IsReadByGuardian,
    bool IsMine,
    bool IsContentHidden,
    DateTimeOffset? RunningSince,
    bool IsLeftOpenTooLong,
    int? ActualMinutes,
    string? SessionNote,
    string? InternalNote,
    IepPerson? RecordedBy,
    IepPerson? SignedBy,
    DateTimeOffset? SignedAt,
    IepPerson? CompletedBy,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<string>? Missing,
    IReadOnlyList<IepSessionObjective> Board,
    IReadOnlyList<IepSessionChange> Changes,
    IReadOnlyList<IepSessionQuestion> Questions,
    IReadOnlyList<IepRequiredFile> RequiredFiles,
    IReadOnlyList<IepSessionFile> Files,
    IReadOnlyList<IepSessionFileRemoval> FileRemovals,
    bool AreFilesOfGroup,
    bool CanAddFile,
    bool CanRequireFile,
    bool CanStart,
    bool CanEnterAsHeld,
    bool CanUndoStart,
    bool CanRecord,
    bool CanSign,
    bool CanComplete,
    bool CanMarkNotHeld,
    bool CanSetBack,
    bool CanSetSubstitute,
    bool CanChange,
    bool CanPropose,
    bool CanDecide,
    bool CanSetGuardianView,
    uint Version);

/// <summary>For whoever reads the IEP.</summary>
public sealed record GetSessionQuery(Guid SessionId) : IQuery<IepSessionRecord>;

/// <summary>The result of one objective as somebody records it. The shape is that of <see cref="IepSessionResult"/>. With nothing but the objective it is
/// blank, and clears the result.</summary>
public sealed record SessionResultValues(
    Guid? ObjectiveId, int? Score, decimal? Quantity, int? Correct, int? Attempts, string? HelpGiven, string? Note);

/// <summary>The answer to one question of a session form. A blank one clears it.</summary>
public sealed record SessionAnswerValues(Guid? QuestionId, string? Answer);

/// <summary>The record of a session. The held date, the minutes and the notes are always sent, also when they stay as they are.</summary>
/// <param name="HeldDate">Null for none yet, like the minutes and the notes.</param>
/// <param name="Results">At most one for each objective. One that is left out stays as it is, and a blank one is cleared.</param>
/// <param name="Answers">The same for each question; null leaves out all. On a Complete session they stay as they are.</param>
public sealed record SessionRecordValues(
    DateOnly? HeldDate, int? ActualMinutes, string? SessionNote, string? InternalNote, IReadOnlyList<SessionResultValues>? Results,
    IReadOnlyList<SessionAnswerValues>? Answers = null);

/// <summary>Makes a Planned session of an Active IEP a Draft that is running and is held today. Refused while the student, who holds it or its Room is in another
/// running session.</summary>
/// <param name="ExpectedVersion">That of the session, as in each of these.</param>
/// <param name="AlreadyHeld">It took place before: on its planned date, or today without one. It does not run, so nothing is in its way.</param>
public sealed record StartSessionCommand(Guid SessionId, uint? ExpectedVersion, bool AlreadyHeld = false) : ICommand<IepSessionRecord>;

/// <summary>Makes a Draft without a result or a note Planned again.</summary>
public sealed record UndoSessionStartCommand(Guid SessionId, uint? ExpectedVersion) : ICommand<IepSessionRecord>;

/// <summary>What saves the record of a session, whatever else it does.</summary>
public interface ISessionRecordCommand
{
    Guid SessionId { get; }

    SessionRecordValues? Record { get; }

    /// <summary>That of the session.</summary>
    uint? ExpectedVersion { get; }
}

/// <summary>Saves the record of a Draft or an Incomplete session.</summary>
/// <param name="KeepRunning">It goes on running, as when the page saves by itself. Otherwise it is saved for later.</param>
public sealed record RecordSessionCommand(Guid SessionId, SessionRecordValues? Record, bool KeepRunning, uint? ExpectedVersion)
    : ICommand<IepSessionRecord>, ISessionRecordCommand;

/// <summary>Saves the record of a Draft and signs it, or does neither.</summary>
/// <param name="FinishLater">With something missing it becomes Incomplete. Otherwise that refuses the signature.</param>
public sealed record SignSessionCommand(Guid SessionId, SessionRecordValues? Record, bool FinishLater, uint? ExpectedVersion)
    : ICommand<IepSessionRecord>, ISessionRecordCommand;

/// <summary>Saves the record of an Incomplete session and makes it Complete, or does neither.</summary>
public sealed record CompleteSessionCommand(Guid SessionId, SessionRecordValues? Record, uint? ExpectedVersion)
    : ICommand<IepSessionRecord>, ISessionRecordCommand;

/// <summary>A session of the caller that still needs something from them.</summary>
/// <param name="RunningSince">As on <see cref="IepSessionRecord"/>, like <paramref name="IsLeftOpenTooLong"/>.</param>
/// <param name="Missing">Of an Incomplete one, as on <see cref="IepSessionRecord"/>; null of the others.</param>
public sealed record SessionNeedingAction(
    IepStudent Student, Guid IepId, IepSession Session, DateTimeOffset? RunningSince, bool IsLeftOpenTooLong, IReadOnlyList<string>? Missing);

/// <summary>The sessions that the caller holds and that need recording, are a Draft or are Incomplete, over the students of
/// <see cref="ListMySessionsQuery"/>. In this order, and in each the longest ago first.</summary>
public sealed record ListMySessionsNeedingActionQuery(int Page = 1, int PageSize = 20) : IQuery<PageResponse<SessionNeedingAction>>;
