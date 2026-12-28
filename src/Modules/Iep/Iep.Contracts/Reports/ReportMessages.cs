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

public sealed record ReportDiscard(string Reason, IepPerson By, DateTimeOffset At);

/// <param name="Guardian">Null when their account was erased since.</param>
public sealed record ReportOpeningItem(IepPerson? Guardian, DateTimeOffset OpenedAt);

/// <summary>A progress report as the staff read it.</summary>
/// <param name="Status"><c>Draft</c>, <c>Discarded</c> or <c>Published</c>.</param>
/// <param name="Content">Exactly what the guardians read. Of a Draft it is worked out now, and so it is of a Discarded one.</param>
/// <param name="Objectives">In the order of the IEP.</param>
/// <param name="Fingerprint">Of the content, for the publishing; null when there is nothing to publish.</param>
/// <param name="IsShownToGuardians">The guardians see something of the IEP now. Without that a Draft is not published.</param>
/// <param name="Openings">Which guardians opened it, the first one first.</param>
/// <param name="DiscussionId">The conversation about the report; null while there is none, and for a care team member.</param>
/// <param name="CanEdit">The caller writes the comments, publishes and discards.</param>
public sealed record ProgressReportItem(
    Guid Id, Guid IepId, IepStudent Student, string Status, GuardianReportContent Content, IReadOnlyList<ReportObjectiveItem> Objectives, string? Fingerprint,
    bool IsShownToGuardians, ReportDecision Created, ReportDecision? Published, ReportDiscard? Discarded, IReadOnlyList<ReportOpeningItem> Openings, Guid? DiscussionId,
    bool CanEdit, uint Version);

public sealed record ProgressReportSummary(
    Guid Id, string Status, DateOnly FirstDay, DateOnly LastDay, ReportDecision Created, DateTimeOffset? PublishedAt, DateTimeOffset? DiscardedAt);

/// <summary>A Draft that waits for a Supervisor to publish or discard it.</summary>
public sealed record ReportToPublish(Guid ReportId, Guid IepId, IepStudent Student, DateOnly FirstDay, DateOnly LastDay, DateTimeOffset CreatedAt);

/// <summary>A Supervisor makes a Draft for a period of an Active or a Completed IEP. A Complete session was held in it.</summary>
public sealed record CreateProgressReportCommand(Guid IepId, DateOnly? FirstDay, DateOnly? LastDay) : ICommand<ProgressReportItem>;

/// <summary>The reports of the IEP that the caller reads, the newest first.</summary>
public sealed record ListProgressReportsQuery(Guid IepId) : IQuery<IReadOnlyList<ProgressReportSummary>>;

/// <summary>A Draft and a Discarded one for the Supervisors and the care team, a published one for every reader of the IEP.</summary>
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
