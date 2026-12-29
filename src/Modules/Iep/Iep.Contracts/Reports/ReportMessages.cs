using BuildingBlocks.Messaging;
using Iep.Contracts.Ieps;

namespace Iep.Contracts.Reports;

/// <summary>An internal note on an objective. No guardian reads it.</summary>
/// <param name="By">The last one who wrote it.</param>
public sealed record ReportNoteItem(string Text, IepPerson By, DateTimeOffset At);

/// <summary>An objective that the report is about, for what the staff write on it. It is there also when the guardians are shown no skills.</summary>
/// <param name="Status">As on <see cref="GuardianReportSkill"/>.</param>
/// <param name="Comment">The Supervisor's, for the guardians; null for none.</param>
/// <param name="Note">Null for none.</param>
/// <param name="CanNote">The caller writes the note, while the report is a Draft.</param>
public sealed record ReportObjectiveItem(Guid ObjectiveId, IepText Performance, string Status, string? Comment, ReportNoteItem? Note, bool CanNote);

public sealed record ReportDecision(IepPerson By, DateTimeOffset At);

/// <param name="By">Null when the system prepared it.</param>
public sealed record ReportCreated(IepPerson? By, DateTimeOffset At);

/// <param name="Reason">Of a person; null when the system discarded it, like <paramref name="By"/>.</param>
/// <param name="Code">In place of the reason: <c>IepReopened</c> or <c>ReportWithdrawn</c>.</param>
public sealed record ReportDiscard(string? Reason, string? Code, IepPerson? By, DateTimeOffset At);

public sealed record ReportWithdrawal(string Reason, IepPerson By, DateTimeOffset At);

/// <summary>A version of a report, as the others name it.</summary>
/// <param name="IepReopenedOn">As on <see cref="ProgressReportItem"/>.</param>
public sealed record ReportVersionItem(Guid Id, int VersionNumber, string Status, DateTimeOffset? PublishedAt, DateOnly? IepReopenedOn);

/// <param name="Guardian">Null when their account was erased since.</param>
public sealed record ReportOpeningItem(IepPerson? Guardian, DateTimeOffset OpenedAt);

/// <summary>A progress report as the staff read it: one version.</summary>
/// <param name="Kind"><c>OnDemand</c>, <c>Term</c> or <c>Final</c>.</param>
/// <param name="Term">Only of a <c>Term</c> report.</param>
/// <param name="Status"><c>Draft</c>, <c>Discarded</c>, <c>Published</c>, <c>Replaced</c> or <c>Withdrawn</c>.</param>
/// <param name="Content">Exactly what the guardians read. Of a Draft it is worked out now, and so it is of a Discarded one.</param>
/// <param name="Objectives">In the order of the IEP.</param>
/// <param name="Fingerprint">Of the content, for the publishing; null when there is nothing to publish.</param>
/// <param name="IsShownToGuardians">The guardians see something of the IEP now. Without that a Draft is not published.</param>
/// <param name="Openings">Which guardians opened this version, the first one first.</param>
/// <param name="DiscussionId">The conversation about the report, one for all its versions; null while there is none, and for a care team member.</param>
/// <param name="ReportRequestId">The report request that this version was made for, for the Supervisors only; null for none, and once the request is out of
/// reach.</param>
/// <param name="IepReopenedOn">The day on which the IEP was reopened after this <c>Final</c> report was published; null for every other one.</param>
/// <param name="NewFinalReportComes">A new final report is to take the place of this one, from before the reopening: the IEP is Active, or was Completed and a
/// Draft follows this report. Else false.</param>
/// <param name="IepReopeningReason">Why. Not for the guardians.</param>
/// <param name="DataChanged">Only of the <c>Published</c> one: a session of its period was completed or changed since.</param>
/// <param name="VersionNumber">From 1.</param>
/// <param name="Versions">Those that the caller reads, the newest first, this one too. Not the Discarded ones.</param>
/// <param name="FollowsId">The version before it; null for the first.</param>
/// <param name="CanEdit">The caller writes the comments, publishes and discards.</param>
/// <param name="AllowsNewVersion">Nothing about the report or its IEP keeps a Supervisor from making a next version, or from publishing the Draft of one. The same for every
/// reader, and it does not say that there is such a Draft. Whether the caller makes one now is <paramref name="CanMakeNewVersion"/>.</param>
/// <param name="CanDecide">The caller decides on the <paramref name="Decisions"/>. The other readers only see them.</param>
/// <param name="Decisions">Null, like <paramref name="Information"/>, of a report that is neither a <c>Draft</c> nor <c>Published</c>.</param>
public sealed record ProgressReportItem(
    Guid Id, Guid IepId, IepStudent Student, string Kind, ReportTerm? Term, string Status, GuardianReportContent Content,
    IReadOnlyList<ReportObjectiveItem> Objectives, string? Fingerprint, bool IsShownToGuardians, ReportCreated Created, ReportDecision? Published,
    ReportDiscard? Discarded, ReportWithdrawal? Withdrawn, IReadOnlyList<ReportOpeningItem> Openings, Guid? DiscussionId, Guid? ReportRequestId, DateOnly? IepReopenedOn,
    bool NewFinalReportComes, string? IepReopeningReason, bool DataChanged, int VersionNumber, IReadOnlyList<ReportVersionItem> Versions, Guid? FollowsId, bool CanEdit,
    bool AllowsNewVersion, bool CanMakeNewVersion, bool CanWithdraw, bool CanDecide, ReportDecisions? Decisions, ReportInformation? Information, uint Version);

/// <summary>One version. The fields are those of <see cref="ProgressReportItem"/>.</summary>
public sealed record ProgressReportSummary(
    Guid Id, string Kind, ReportTerm? Term, string Status, DateOnly FirstDay, DateOnly LastDay, int VersionNumber, ReportCreated Created,
    DateTimeOffset? PublishedAt, DateTimeOffset? DiscardedAt, DateTimeOffset? ReplacedAt, DateTimeOffset? WithdrawnAt, DateOnly? IepReopenedOn, bool DataChanged);

/// <summary>A Draft that waits for a Supervisor to publish or discard it.</summary>
public sealed record ReportToPublish(
    Guid ReportId, Guid IepId, IepStudent Student, string Kind, ReportTerm? Term, int VersionNumber, DateOnly FirstDay, DateOnly LastDay, DateTimeOffset CreatedAt);

/// <summary>A Supervisor makes a Draft for a period of an Active or a Completed IEP. A Complete session was held in it.</summary>
/// <param name="ReportRequestId">The report request of a guardian that it is to answer: once the report is published it is linked there. Null for none.</param>
public sealed record CreateProgressReportCommand(Guid IepId, DateOnly? FirstDay, DateOnly? LastDay, Guid? ReportRequestId = null) : ICommand<ProgressReportItem>;

/// <summary>The reports of the IEP that the caller reads, every version of each, the newest first.</summary>
public sealed record ListProgressReportsQuery(Guid IepId) : IQuery<IReadOnlyList<ProgressReportSummary>>;

/// <summary>A Draft and a Discarded one for the Supervisors and the care team, one that was published for every reader of the IEP.</summary>
public sealed record GetProgressReportQuery(Guid Id) : IQuery<ProgressReportItem>;

/// <summary>Every Draft about the students whose Supervisor the caller is, the one that waits longest first. Empty for everyone else.</summary>
public sealed record ListReportsToPublishQuery : IQuery<IReadOnlyList<ReportToPublish>>;

/// <param name="Text">Empty for none, as for the two after it.</param>
public sealed record WriteReportCommentCommand(Guid Id, string? Text, uint? ExpectedVersion) : ICommand<ProgressReportItem>;

public sealed record WriteReportObjectiveCommentCommand(Guid Id, Guid ObjectiveId, string? Text, uint? ExpectedVersion) : ICommand<ProgressReportItem>;

/// <summary>For who is responsible for the objective and the Supervisors.</summary>
public sealed record WriteReportNoteCommand(Guid Id, Guid ObjectiveId, string? Text, uint? ExpectedVersion) : ICommand<ProgressReportItem>;

/// <param name="Fingerprint">Of the content that the Supervisor read.</param>
public sealed record PublishProgressReportCommand(Guid Id, string? Fingerprint, uint? ExpectedVersion) : ICommand<ProgressReportItem>;

public sealed record DiscardProgressReportCommand(Guid Id, string? Reason, uint? ExpectedVersion) : ICommand<ProgressReportItem>;

/// <summary>A Supervisor makes a Draft of the next version of a published report. It is published and discarded like any other.</summary>
public sealed record MakeReportVersionCommand(Guid Id) : ICommand<ProgressReportItem>;

/// <summary>A Supervisor takes a published report back. The guardians read no version of it any more, and its discussion closes.</summary>
public sealed record WithdrawProgressReportCommand(Guid Id, string? Reason, uint? ExpectedVersion) : ICommand<ProgressReportItem>;
