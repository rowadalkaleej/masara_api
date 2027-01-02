using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Iep.Contracts.Reports;

namespace Iep.Contracts.Ieps;

/// <summary>Why a student is on the branch overview: an item of the attention list.</summary>
/// <param name="Kind">As on <see cref="AttentionItem"/>.</param>
/// <param name="WaitingDays">Calendar days in the branch. 0 since today.</param>
/// <param name="SubjectId">What a button acts on, as on <see cref="AttentionItem"/>. Null for whoever only reads, like <paramref name="IepId"/>.</param>
/// <param name="Objective">What the objective says that the student does; null when it is about none.</param>
public sealed record OverviewReason(string Kind, int WaitingDays, Guid? SubjectId, Guid? IepId, IepText? Objective);

public sealed record OverviewRow(IepStudent Student, OverviewReason Reason);

/// <param name="Kind"><c>ToApprove</c>, <c>Mastery</c>, <c>Reports</c>, <c>Sessions</c>, <c>Conversations</c> or <c>Dates</c>.</param>
/// <param name="Students">How many have a reason of this kind, so how many rows there are with it.</param>
public sealed record OverviewKindCount(string Kind, int Students);

/// <summary>The live view of the special education students of one branch (glossary: Branch overview). The numbers count students, each once.</summary>
/// <param name="CanDecide">The caller is a Supervisor there or the Head Supervisor. The others only read.</param>
/// <param name="WaitingForDecision">Students for whom at least one decision waits.</param>
/// <param name="WorthALook">Students with other reasons only.</param>
/// <param name="NothingWaits">Students without a reason. <see cref="ListNothingWaitsQuery"/> has them.</param>
/// <param name="Kinds">In a fixed order, without those that no student has.</param>
/// <param name="Decisions">The rows that wait for a decision, the longest waiting first. Of the asked kind only, as are those of <paramref name="Looks"/>.</param>
/// <param name="WeekToApprove">The first school day of the next week of the branch that has not begun, while something is planned or to be planned in it and its Class
/// Schedule is not approved. Always null for whoever only reads.</param>
public sealed record BranchOverview(
    Guid BranchId, string BranchNameAr, string BranchNameEn, bool CanDecide, int WaitingForDecision, int WorthALook, int NothingWaits,
    IReadOnlyList<OverviewKindCount> Kinds, IReadOnlyList<OverviewRow> Decisions, IReadOnlyList<OverviewRow> Looks, DateOnly? WeekToApprove);

/// <summary>For the Supervisors of the branch and the Head Supervisor, and to read only for its Branch Managers and Academic Coordinators and the Organization
/// Administrators. 403 for everyone else, and 404 for a branch out of reach.</summary>
/// <param name="Kind">Only the rows with a reason of this kind, each by the same rule among those of the kind. Null for all.</param>
public sealed record GetBranchOverviewQuery(Guid? BranchId, string? Kind) : IQuery<BranchOverview>;

/// <summary>The special education students of the branch for whom nothing waits, by name. For the same people as <see cref="GetBranchOverviewQuery"/>.</summary>
public sealed record ListNothingWaitsQuery(Guid? BranchId, int Page, int PageSize, string? Sort = null) : IQuery<PageResponse<IepStudent>>;

/// <summary>One branch in numbers.</summary>
/// <param name="Students">Its special education students.</param>
/// <param name="LongestWaitDays">Of a decision; null when none waits.</param>
public sealed record OverviewBranchLine(
    Guid BranchId, string NameAr, string NameEn, bool CanDecide, int Students, int WaitingForDecision, int? LongestWaitDays, int OverdueConversations);

/// <summary>Every branch whose overview the caller may open, the one with the most students waiting first. 403 for whoever may open none.</summary>
public sealed record ListOverviewBranchesQuery : IQuery<IReadOnlyList<OverviewBranchLine>>;

public sealed record OverviewFound(IepStudent Student, Guid BranchId, string BranchNameAr, string BranchNameEn);

/// <summary>The special education students with this in their name or student number, in the branches of <see cref="ListOverviewBranchesQuery"/>: the first ones by
/// name.</summary>
public sealed record SearchOverviewQuery(string? Search, string? Sort = null) : IQuery<OverviewSearch>;

/// <param name="HasMore">There are others: whoever does not find the student writes more of the name.</param>
public sealed record OverviewSearch(IReadOnlyList<OverviewFound> Items, bool HasMore);

/// <param name="Status"><c>None</c>, <c>ToPublish</c>, <c>Published</c>, or <c>DataChanged</c> for a published one.</param>
/// <param name="PublishedOn">In the branch; null while it is not published.</param>
public sealed record OverviewReport(string Status, DateOnly? PublishedOn);

/// <summary>How the Active IEP goes, or without one the last that was in force.</summary>
/// <param name="Status"><c>Active</c>, <c>Completed</c> or <c>Cancelled</c>.</param>
/// <param name="EndedHow"><c>ByItself</c>, <c>ByHand</c>, <c>Cancelled</c> or <c>NextActivated</c>. Null of an Active one, like <paramref name="EndedOn"/>.</param>
/// <param name="EndedOn">The day in the branch.</param>
/// <param name="SessionsHeld">The Complete ones of all <paramref name="Sessions"/>.</param>
/// <param name="Sessions">Without those that the end of the IEP took.</param>
public sealed record OverviewIep(
    Guid Id, string Status, string? EndedHow, DateOnly? EndedOn, IepProgressAverage Progress, int SessionsHeld, int Sessions, int OpenFlags);

/// <param name="Decisions">Everything that waits for a decision about the student, the longest waiting first.</param>
/// <param name="Looks">What is worth a look, in the same order.</param>
/// <param name="Iep">Null when no IEP was in force yet.</param>
/// <param name="Report">The newest one of the student, whichever IEP it is about, that is not discarded, withdrawn or replaced.</param>
public sealed record OverviewStudent(
    IepStudent Student, Guid BranchId, bool CanDecide, IReadOnlyList<OverviewReason> Decisions, IReadOnlyList<OverviewReason> Looks, OverviewIep? Iep,
    OverviewReport Report);

/// <summary>An opened row. 404 also for a student who is no special education student.</summary>
public sealed record GetOverviewStudentQuery(Guid StudentId) : IQuery<OverviewStudent>;

/// <summary>The Drafts of reports about students who left the school, who are on no overview. For the Supervisors of the branch that their file is in and the Head
/// Supervisor, the one that waits longest first. Empty for everyone else.</summary>
public sealed record ListReportsOfWhoLeftQuery : IQuery<IReadOnlyList<ReportToPublish>>;
