using BuildingBlocks.Events;
using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

// What a session asks by its session forms, and its files. None of these moves the version of the session: a file takes minutes to come, and the page saves the
// record meanwhile.

/// <summary>A question of the session forms of the IEP, in one session.</summary>
/// <param name="Timing"><c>BeforeSession</c> or <c>DuringOrAfterSession</c>.</param>
/// <param name="IsRequired">False for one that was answered and is no longer asked.</param>
/// <param name="Answer">Null without one.</param>
/// <param name="IsMissing">It is required and has no answer.</param>
public sealed record IepSessionQuestion(Guid Id, IepText Text, string Timing, bool IsRequired, string? Answer, bool IsMissing);

/// <summary>A file that a session needs before it is Complete.</summary>
/// <param name="Id">Null when a session form requires it.</param>
/// <param name="Kind">As on <see cref="IepSessionFile"/>.</param>
/// <param name="IsMissing">The session has too few files of this kind. Each that is required needs one of its own.</param>
/// <param name="CanRemove">The caller takes back that it is required.</param>
public sealed record IepRequiredFile(Guid? Id, string Kind, bool IsMissing, bool CanRemove);

/// <summary>A file of a session.</summary>
/// <param name="Kind"><c>Audio</c>, <c>Video</c>, <c>Photo</c> or <c>ReportFile</c>.</param>
/// <param name="IsShownToGuardian">A Supervisor shows it. The guardians see it only while they read the session.</param>
/// <param name="CanRemove">The caller removes it now, or proposes that: which one says <paramref name="RemovalNeeds"/>.</param>
/// <param name="RemovalNeeds">Null when it goes at once and without a word. <c>Reason</c>: it goes at once, with a reason. <c>Decision</c>: with a reason, and
/// a Supervisor decides. Only with <paramref name="CanRemove"/>.</param>
/// <param name="CanShow">The caller shows it to the guardians or hides it.</param>
public sealed record IepSessionFile(
    Guid Id, string Kind, string FileName, string ContentType, long SizeBytes, IepPerson AddedBy, DateTimeOffset AddedAt, bool IsAddedAfterSigning,
    bool IsShownToGuardian, bool CanRemove, string? RemovalNeeds, bool CanShow);

/// <summary>That a file is to go from a signed session, whatever became of it.</summary>
/// <param name="FileId">Also once the file was removed. Who opened it can still be read by it.</param>
/// <param name="FileName">Of a removed file that the caller can open by its id: whoever may change the IEP, while its content is there. Else null.</param>
/// <param name="Kind">Of the file.</param>
/// <param name="Status">As on <see cref="IepSessionChange"/>, like the rest. <c>Accepted</c> and <c>Applied</c>: the file was removed.</param>
/// <param name="CanDecide">The caller accepts or rejects it now.</param>
public sealed record IepSessionFileRemoval(
    Guid Id, Guid FileId, string? FileName, string Kind, string Status, IepPerson By, DateTimeOffset At, string Reason, IepPerson? DecidedBy, DateTimeOffset? DecidedAt,
    string? RejectReason, string? RejectCode, bool CanDecide);

/// <summary>Adds a file to a session that was started. For who may record it, also once it is signed.</summary>
/// <param name="Kind">As on <see cref="IepSessionFile"/>. The content has to be of it.</param>
/// <param name="Content">Can be read again from the start. Null without a file.</param>
public sealed record AddSessionFileCommand(Guid SessionId, string? Kind, string? FileName, long Size, Stream? Content) : ICommand<IepSessionRecord>;

/// <summary>Removes a file. Before the signature it goes at once and for good. After it, that of a Supervisor goes at once too, and anybody else's proposal waits for one. A
/// Supervisor who removes one while a proposal waits accepts that.</summary>
/// <param name="Reason">Needed after the signature, but not when a proposal waits: that has one.</param>
public sealed record RemoveSessionFileCommand(Guid SessionId, Guid FileId, string? Reason) : ICommand<IepSessionRecord>;

/// <summary>The file is hidden from the session, and kept. For who may change the IEP, like the next one.</summary>
public sealed record AcceptSessionFileRemovalCommand(Guid SessionId, Guid RemovalId) : ICommand<IepSessionRecord>;

/// <summary>The file stays.</summary>
public sealed record RejectSessionFileRemovalCommand(Guid SessionId, Guid RemovalId, string? Reason) : ICommand<IepSessionRecord>;

/// <summary>Shows one file to the guardians, or hides it again. For who may change the IEP, also once it ended.</summary>
public sealed record SetSessionFileGuardianViewCommand(Guid SessionId, Guid FileId, bool? IsShown) : ICommand<IepSessionRecord>;

/// <summary>Requires a file of a kind in this session alone, before it is Complete. For who may change the IEP, like the next one.</summary>
public sealed record RequireSessionFileCommand(Guid SessionId, string? Kind) : ICommand<IepSessionRecord>;

/// <summary>It is no longer required. The files of the session stay.</summary>
public sealed record StopRequiringSessionFileCommand(Guid SessionId, Guid RequiredFileId) : ICommand<IepSessionRecord>;

/// <summary>For whoever reads what is in the session, and of a removed file for who may change the IEP. It is logged.</summary>
public sealed record OpenSessionFileCommand(Guid SessionId, Guid FileId) : ICommand<IepFileContent>;

/// <summary>Who opened a file, the newest first, also once it was removed. For who may change the IEP.</summary>
public sealed record ListSessionFileOpeningsQuery(Guid SessionId, Guid FileId) : IQuery<IReadOnlyList<IepFileOpeningItem>>;

/// <summary>For the guardians of the child, while a Supervisor shows them the sessions of the IEP, this session and this file. It is logged.</summary>
public sealed record OpenGuardianSessionFileCommand(Guid StudentId, Guid IepId, Guid FileId) : ICommand<IepFileContent>;

/// <summary><see cref="By"/> proposed to remove a file of a signed session, which waits for a Supervisor's decision.</summary>
public sealed record SessionFileRemovalProposed(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SessionId, Guid RemovalId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> accepted or rejected such a proposal. The session has the reason.</summary>
/// <param name="By">Null when the system rejected it, because the IEP ended.</param>
public sealed record SessionFileRemovalDecided(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SessionId, Guid RemovalId, Guid? By) : IIntegrationEvent;

/// <summary>The guardians can see files of a session that they could not see before: a Supervisor shows them, and the session is theirs to read.
/// <see cref="By"/> took the last step to it.</summary>
public sealed record SessionFilesShown(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SessionId, IReadOnlyList<Guid> FileIds, Guid By) : IIntegrationEvent;
