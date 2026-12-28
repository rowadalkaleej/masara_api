using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using Iep.Contracts.Ieps;

namespace Iep.Contracts.Reports;

// What a guardian reads of the progress reports of their child. Every value is put here by hand: nothing that is added to the answer for the staff, or to
// what is stored, comes along. What a Supervisor hides on the IEP is not in the answer, and nothing says that it is hidden.

/// <param name="Gender"><c>Male</c> or <c>Female</c>; null when nobody knows it.</param>
public sealed record GuardianReportStudent(string FullNameAr, string? FullNameEn, string? Gender);

/// <summary>What the first sentence is made of.</summary>
/// <param name="MasteredInPeriod">How many skills were mastered in the period, and still were at its end.</param>
/// <param name="WorkingOn">How many the child was working on at its end.</param>
public sealed record GuardianReportHeadline(int MasteredInPeriod, int WorkingOn);

/// <param name="Value">In the measure of the skill, as on <see cref="IepLatestResult"/>.</param>
/// <param name="Date">Null when nobody knows the day of a baseline.</param>
public sealed record GuardianReportResult(decimal Value, DateOnly? Date);

/// <summary>Something that happened to a skill in the period.</summary>
/// <param name="Kind"><c>TargetChanged</c>, <c>Mastered</c>, <c>Reopened</c> or <c>Stopped</c>.</param>
/// <param name="From">Only of a target, like <paramref name="To"/>.</param>
/// <param name="Reason">Of one that was mastered or stopped, and of a target, as it was written. Not there when nobody gave one: a target that was changed before
/// a reason was asked for has none.</param>
public sealed record GuardianReportChange(
    string Kind, DateOnly Date,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? To,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason);

/// <summary>How far the child was on a skill at the end of the period. There is no percent of the skill: the word and the steps stand for it.</summary>
/// <param name="Word"><c>JustStarting</c>, <c>Progressing</c>, <c>CloseToMastery</c> or <c>Mastered</c>.</param>
/// <param name="Steps">How many of the five steps are filled. Not there when there is no bar.</param>
/// <param name="MeasurementType"><c>Rating</c>, <c>Quantity</c> or <c>PercentCorrect</c>. All numbers are in it.</param>
/// <param name="Unit">Only of a quantity.</param>
/// <param name="Direction"><c>HigherIsBetter</c> or <c>LowerIsBetter</c>.</param>
/// <param name="Start">The result at the start of the period; in a <c>Final</c> report the baseline.</param>
/// <param name="Now">The last result by the end of the period. Null without one.</param>
/// <param name="Points">The results line of the chart, by day.</param>
/// <param name="FollowUpCheck"><c>Holding</c> or <c>WorkedOnAgain</c>. Only when a follow-up check in the period says one of the two.</param>
public sealed record GuardianReportProgress(
    string Word,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Steps,
    string MeasurementType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IepText? Unit,
    string Direction, GuardianReportResult? Start, GuardianReportResult? Now, decimal? Target, GuardianReportResult? Baseline,
    IReadOnlyList<GuardianReportResult> Points,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FollowUpCheck);

/// <summary>A skill, which is what the guardians call an objective.</summary>
/// <param name="Status"><c>Mastered</c>: what the child can do now. <c>InProgress</c>: what the school is working on. <c>NotStarted</c> and <c>Stopped</c>.</param>
/// <param name="Comment">The Supervisor's, as written.</param>
/// <param name="Changes">The first one first.</param>
/// <param name="Progress">Only of the first two statuses.</param>
/// <param name="CarriesOver">Only in a <c>Final</c> report, once it is known: whether the next IEP goes on with it.</param>
public sealed record GuardianReportSkill(
    IepText Name, string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Comment,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GuardianReportChange>? Changes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GuardianReportProgress? Progress,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CarriesOver);

public sealed record GuardianReportActivity(IepText Skill, IepText Instruction);

/// <param name="Reason"><c>StudentAbsent</c>, <c>StaffAbsent</c>, <c>SchoolClosed</c> or <c>Other</c>.</param>
public sealed record GuardianReportNotHeld(string Reason, int Count);

/// <summary>What became of the sessions of the period. The four numbers add up to <paramref name="Total"/>.</summary>
/// <param name="Reasons">Of those that were not held.</param>
/// <param name="BeingCompleted">Their record is not finished. Nothing else is said of them.</param>
/// <param name="NotRecorded">They were planned in the period, and nothing is recorded of them yet.</param>
public sealed record GuardianReportSessions(int Total, int Held, int NotHeld, IReadOnlyList<GuardianReportNotHeld> Reasons, int BeingCompleted, int NotRecorded);

/// <summary>The letter.</summary>
/// <param name="Headline">Not there when no skill is shown.</param>
/// <param name="Message">The Supervisor's, as written.</param>
/// <param name="Skills">In the order of the IEP.</param>
/// <param name="AtHome">What the family can do.</param>
public sealed record GuardianReportContent(
    DateOnly FirstDay, DateOnly LastDay, GuardianReportStudent Student,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GuardianReportHeadline? Headline,
    string? Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GuardianReportSkill>? Skills,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GuardianReportActivity>? AtHome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GuardianReportSessions? Sessions);

/// <summary>The term of a report, with the names that it had when the report was prepared.</summary>
public sealed record ReportTerm(IepText Name, IepText AcademicYear);

/// <param name="Id">Of the newest version, also when an older one was asked for.</param>
/// <param name="Kind"><c>OnDemand</c>, <c>Term</c> or <c>Final</c>.</param>
/// <param name="Term">Only of a <c>Term</c> report.</param>
/// <param name="Supervisor">Who published it.</param>
/// <param name="UpdatedOn">The day on which this version was published; null when it is the first.</param>
/// <param name="IepReopenedOn">The day on which the IEP was reopened after this <c>Final</c> report; null for every other one.</param>
/// <param name="NewFinalReportComes">A new final report is to take the place of this one, from before the reopening: the IEP is Active, or was Completed and a
/// Draft follows this report. Else false.</param>
/// <param name="DiscussionId">The conversation about the report; null while nobody opened one.</param>
public sealed record GuardianReport(
    Guid Id, string Kind, ReportTerm? Term, GuardianReportContent Content, GuardianProvider Supervisor, DateTimeOffset PublishedAt, DateOnly? UpdatedOn,
    DateOnly? IepReopenedOn, bool NewFinalReportComes, Guid? DiscussionId);

/// <summary>The fields are those of <see cref="GuardianReport"/>.</summary>
/// <param name="IsOpened">This guardian opened this version before.</param>
public sealed record GuardianReportSummary(
    Guid Id, string Kind, ReportTerm? Term, DateOnly FirstDay, DateOnly LastDay, DateTimeOffset PublishedAt, DateOnly? UpdatedOn, DateOnly? IepReopenedOn,
    bool IsOpened);

/// <summary>A published report that the signed-in guardian has not opened.</summary>
/// <param name="IsUpdated">It is not the first version.</param>
public sealed record UnopenedReport(Guid StudentId, Guid ReportId, string Kind, DateOnly FirstDay, DateOnly LastDay, bool IsUpdated);

/// <summary>A guardian of the student opens a published report. The first time is kept, and what they were told of the report is read by it.</summary>
public sealed record OpenGuardianReportCommand(Guid StudentId, Guid ReportId) : ICommand<GuardianReport>;

/// <summary>The published reports of the child, for the same people, the newest first.</summary>
public sealed record ListGuardianReportsQuery(Guid StudentId) : IQuery<IReadOnlyList<GuardianReportSummary>>;

/// <summary>Over all children of the signed-in guardian, the first published first. For their home page and their menu.</summary>
public sealed record ListUnopenedReportsQuery : IQuery<IReadOnlyList<UnopenedReport>>;
