using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Iep.Contracts.Ieps;

public sealed record IepStudent(Guid Id, string StudentNumber, string FullNameAr, string? FullNameEn);

public sealed record IepPerson(Guid Id, string FullName, string? FullNameEn);

/// <summary>An entry of the catalog with the names it had when it was picked.</summary>
public sealed record IepEntry(Guid Id, string Code, string NameAr, string NameEn);

public sealed record IepText(string? Ar, string? En);

/// <param name="EndMonths">Not included.</param>
/// <param name="IsChosen">A Supervisor chose it. False when it follows from the student's age.</param>
public sealed record IepAgeRange(Guid Id, string Code, string NameAr, string NameEn, int StartMonths, int EndMonths, bool IsChosen);

/// <summary>Reach the target in this many sessions, in a row or not.</summary>
public sealed record IepMasteryRule(int Sessions, bool Consecutive);

/// <summary>The settings the IEP took from its template, with the names and values of the template
/// (<c>Catalog.Contracts.IepTemplates.IepTemplateSettings</c>).</summary>
/// <param name="ChangedByHand">The names of those a person changed.</param>
public sealed record IepSettingsItem(
    string Length,
    int? LengthMonths,
    int NoticeDays,
    int GraceDays,
    string BehaviourPlan,
    string TransitionPlan,
    string FamilyRole,
    string Consultation,
    int? SessionsWithoutImprovement,
    int? DaysWithoutSession,
    int? FollowUpCheckDays,
    IepMasteryRule MasteryRule,
    IReadOnlyList<string> GuardianSees,
    IReadOnlyList<string> ChangedByHand);

/// <summary>A weak point or a strength of the diagnosis that goes into the IEP.</summary>
/// <param name="Type"><c>Rating</c>, <c>Quantity</c> or <c>YesNo</c>: which of the three answers it has.</param>
/// <param name="Unit">Only of a quantity, like the target and the direction.</param>
/// <param name="Author">Who signed the section of the diagnosis it comes from.</param>
/// <param name="WaitsFor">Only of a point without an objective: <c>Pick</c> when the catalog links objectives to its skill item, and
/// <c>Objective</c> when it links none, so that it needs an objective.</param>
public sealed record IepPointItem(
    Guid Id, Guid SkillItemId, string NameAr, string NameEn, string Type, IepText? Unit, decimal? Target, string? Direction, int? Rating, decimal? Value,
    bool? IsYes, DateOnly? ScoredOn, bool IsStrength, int? Priority, IepPerson Author, string? WaitsFor);

/// <summary>Why and by whom an objective was stopped.</summary>
public sealed record IepObjectiveStop(string Reason, IepPerson By, DateTimeOffset At);

/// <summary>The one follow-up check of a mastery.</summary>
/// <param name="CheckOn">From this day on it can be recorded. A session that was held before does not take it.</param>
/// <param name="IsDue">The day has come, the IEP is Active, and no Complete session has the check.</param>
/// <param name="Result">That of a Complete session. Null before there is one.</param>
/// <param name="IsBelowMinimum">The result had too few attempts, so it says neither that the skill holds nor that it does not.</param>
/// <param name="IsHolding">The skill is still holding: the result reaches the target as it is now. False when it does not. Null when nothing says either.</param>
public sealed record IepFollowUpCheck(DateOnly CheckOn, bool IsDue, IepLatestResult? Result, bool IsBelowMinimum, bool? IsHolding);

/// <summary>Why and by whom an objective was mastered.</summary>
/// <param name="Reason">Null when the mastery rule was met and nobody gave one.</param>
/// <param name="FollowUpCheck">Null when none is asked for.</param>
public sealed record IepObjectiveMastery(IepPerson By, DateTimeOffset At, string? Reason, IepFollowUpCheck? FollowUpCheck);

/// <summary>Where an objective in somebody's own words stands.</summary>
/// <param name="State"><c>Waiting</c> for a Supervisor, <c>Rejected</c>, or <c>Approved</c> for this IEP.</param>
/// <param name="SentAt">When it was last sent for a decision.</param>
/// <param name="RejectReason">Only of one that a Supervisor rejected.</param>
/// <param name="DecidedBy">Null while it waits, and when the system rejected it.</param>
/// <param name="DecidedAt">Null while it waits.</param>
/// <param name="RejectCode">In place of the reason when the system rejected it: <c>IepEnded</c>.</param>
public sealed record IepOwnText(
    string State, IepPerson Author, DateTimeOffset SentAt, string? RejectReason, IepPerson? DecidedBy, DateTimeOffset? DecidedAt, string? RejectCode);

/// <param name="Note">What will be tried. Null when the target or the mastery rule was changed.</param>
public sealed record IepReviewFlagAnswer(IepPerson By, DateTimeOffset At, string? Note);

/// <summary>That an objective needs review. It changes nothing about the objective.</summary>
/// <param name="Kind"><c>NoImprovement</c>: none of the last results is better than the best one before them. <c>NoSession</c>: it had no session for some
/// days. How many is in the settings of the IEP.</param>
/// <param name="Since">The day on which it was raised, in the branch of the student.</param>
/// <param name="Answer">The last one; null while there is none. The flag stays until its rule no longer holds or somebody dismisses it.</param>
public sealed record IepReviewFlag(Guid Id, string Kind, DateOnly Since, IepReviewFlagAnswer? Answer);

/// <param name="CatalogObjectiveId">Null for one in own words.</param>
/// <param name="Status"><c>NotStarted</c>, <c>InProgress</c>, <c>RuleMet</c>, <c>Mastered</c> or <c>Stopped</c>; null while the IEP is a Draft, and of a
/// Pending objective.</param>
/// <param name="IsPending">In own words and not approved, also when it was rejected.</param>
/// <param name="OwnText">Null for an objective of the catalog.</param>
/// <param name="Stop">Only of a stopped one.</param>
/// <param name="Mastery">Only of a Mastered one, and never on paper.</param>
/// <param name="SourceDiagnoses">The medical diagnoses of the student that offered it, or the category of their educational diagnosis;
/// none when it came from the standard set, or from a point, only.</param>
/// <param name="MeasurementType"><c>Rating</c>, <c>Quantity</c> or <c>PercentCorrect</c>. The baseline and the target are in
/// it.</param>
/// <param name="Trials">Only of a percent: how many are planned for a session; null when nobody said.</param>
/// <param name="MinimumAttempts">Only of a percent: a session with fewer does not count toward mastery.</param>
/// <param name="Baseline">Null when the diagnosis has no score that can be read in this measure.</param>
/// <param name="BaselineOn">The day of the score.</param>
/// <param name="IsBaselineCorrected">A Supervisor set it, so it does not follow the points.</param>
/// <param name="Responsible">Null when nobody is.</param>
/// <param name="Points">What it covers, or covered when it was stopped. None on an objective of a domain without points.</param>
/// <param name="CanEdit">The caller changes how it is measured, its target, mastery rule, strategy, priority and points.</param>
/// <param name="CanEditTarget">The caller changes its target and its mastery rule: whoever has <paramref name="CanEdit"/>, and of a Mastered one, of which
/// nothing else changes, who had it before.</param>
/// <param name="CanEditWording">Only of a Pending one. Saving the wording of a rejected one sends it again.</param>
/// <param name="CanStop">Only on an Active IEP, and not a Pending one.</param>
/// <param name="CanMaster">The same. Unless it is <c>RuleMet</c> it needs a reason.</param>
/// <param name="CanReopen">Only of a Mastered one on an Active IEP.</param>
/// <param name="CanRemove">On a Draft; on an Active IEP only a Pending one.</param>
/// <param name="CanDecide">The caller approves or rejects it: it waits for a Supervisor.</param>
/// <param name="Progress">Null when it has no status.</param>
/// <param name="ReviewFlags">The open ones, at most one of each kind, and only on an Active IEP. Who has <paramref name="CanEdit"/> answers and dismisses them.
/// Never on paper.</param>
public sealed record IepObjectiveItem(
    Guid Id,
    Guid? CatalogObjectiveId,
    IepText Performance,
    IepText Condition,
    IepText Criterion,
    string? Status,
    bool IsPending,
    IepOwnText? OwnText,
    IepObjectiveStop? Stop,
    IepObjectiveMastery? Mastery,
    IReadOnlyList<IepEntry> SourceDiagnoses,
    string MeasurementType,
    IepText? Unit,
    string? Direction,
    int? Trials,
    int? MinimumAttempts,
    decimal? Baseline,
    DateOnly? BaselineOn,
    bool IsBaselineCorrected,
    decimal? Target,
    IepMasteryRule MasteryRule,
    int? Priority,
    IepPerson? Responsible,
    IepEntry? SuggestedStrategy,
    IepText? SuggestedFamilyActivity,
    IReadOnlyList<IepPointItem> Points,
    bool CanEdit,
    bool CanEditTarget,
    bool CanEditWording,
    bool CanChangeResponsible,
    bool CanCorrectBaseline,
    bool CanStop,
    bool CanMaster,
    bool CanReopen,
    bool CanRemove,
    bool CanDecide,
    IepObjectiveProgress? Progress,
    IReadOnlyList<IepReviewFlag> ReviewFlags);

/// <param name="Subject">Only of a goal of the Academic domain; null there while no objective gives it one.</param>
/// <param name="PointsWithoutObjective">The points of the goal that no objective covers yet.</param>
/// <param name="Progress">Null while the IEP is a Draft.</param>
/// <param name="IsMastered">All its objectives are Mastered or Stopped, and at least one is Mastered. A Pending one is not asked.</param>
public sealed record IepGoalItem(
    Guid Id, IepEntry Domain, IepEntry? Subject, IReadOnlyList<IepObjectiveItem> Objectives, IReadOnlyList<IepPointItem> PointsWithoutObjective,
    IepProgressAverage? Progress, bool IsMastered);

/// <summary>Strengths and needs in one domain, a line for each.</summary>
public sealed record IepPresentLevelItem(Guid Id, IepEntry Domain, IepText Strengths, IepText Needs);

/// <param name="HasAccess">False for someone who no longer works as a teacher or specialist in the student's branch.</param>
/// <param name="IsOutsideSpecialization">They hold none of the required specializations. False for everyone while nothing is
/// required.</param>
/// <param name="ResponsibleFor">How many objectives of this IEP they are responsible for, without those that are Stopped or
/// Mastered.</param>
public sealed record IepCareTeamMember(IepPerson User, bool HasAccess, bool IsOutsideSpecialization, int ResponsibleFor);

/// <param name="IsCovered">A care team member with access holds it. When nobody does it is a warning: it blocks nothing.</param>
public sealed record IepRequiredSpecialization(IepEntry Specialization, bool IsCovered);

/// <summary>An IEP in the list of its student.</summary>
/// <param name="Status"><c>Draft</c>, <c>Active</c>, <c>Completed</c> or <c>Cancelled</c>.</param>
/// <param name="StartDate">Null until it is activated, like <paramref name="EndDate"/>.</param>
/// <param name="CanMakeNewDraft">Only on the newest one: the caller can have a new Draft made from the last approved diagnosis
/// (<see cref="MakeDraftIepCommand"/>).</param>
/// <param name="PreparedFromId">The IEP in this list that it was prepared from; null when there was none.</param>
/// <param name="CanPrepareNext">As on <see cref="IepItem"/>, like the two after it.</param>
public sealed record IepSummary(
    Guid Id, string Status, DateTimeOffset CreatedAt, DateOnly ActivateBy, DateOnly? StartDate, DateOnly? EndDate, IepAgeRange? AgeRange, IepEntry Template,
    bool CanMakeNewDraft, Guid? PreparedFromId, bool CanPrepareNext, bool CanReopen, bool CanDelete);

/// <summary>The whole IEP, as its reader may see it.</summary>
/// <param name="ActivateBy">A reminder: nothing is blocked before or after it.</param>
/// <param name="StartDate">The day it was activated, which never changes. Null on a Draft, like <paramref name="EndDate"/>, its last day. An
/// empty date on a service means these.</param>
/// <param name="AgeInMonths">The student's age on the day the IEP was made.</param>
/// <param name="AgeRange">Null when the age is in no Age range.</param>
/// <param name="SetUpAt">When a Supervisor pressed start on the first screen; null until then.</param>
/// <param name="AcademicServices">The goals of the Academic domain, by subject.</param>
/// <param name="SkillServices">The goals of the other domains, by domain.</param>
/// <param name="Placement">Null while none was chosen.</param>
/// <param name="SessionForms">What the sessions of this IEP will ask, by code.</param>
/// <param name="ClassTimetable">The timetable of the student's regular class; null without one.</param>
/// <param name="EarlierClassTimetables">Those that were replaced, the newest first, for a Supervisor; null for anyone else, who may not
/// open them.</param>
/// <param name="TeamMeeting">Null while none was recorded.</param>
/// <param name="Reviews">None is needed. That there is none is said nowhere else.</param>
/// <param name="GuardianView">What the guardian sees; null until the IEP is activated, when they see nothing.</param>
/// <param name="CanEdit">The caller changes this IEP, in the status it has now.</param>
/// <param name="CanSwitchTemplate">The caller gives it another template: only while it is a Draft.</param>
/// <param name="CanActivate">The caller activates it while it is a Draft. What still stands in the way is in <see cref="IepActivation"/>.</param>
/// <param name="CanAddObjective">The caller picks from the objectives that are offered, or writes one in own words.</param>
/// <param name="Ending">Where an Active IEP stands around its end date; null before its notice period, and when it is not Active.</param>
/// <param name="Ended">Null while it is open.</param>
/// <param name="CanChangeEndDate">The caller moves the end date to a later day: while it is Active.</param>
/// <param name="CanComplete">The caller completes it: while it is Active. Something can still be in the way.</param>
/// <param name="CanCancel">The caller cancels it: while it is a Draft or Active.</param>
/// <param name="CanPrint">The caller prints it, in any status.</param>
/// <param name="CanStartReDiagnosis">The caller can start a re-diagnosis of the student now, whatever the status of the IEP, by the route of
/// Diagnosis for it. Nothing starts by itself.</param>
/// <param name="PreparedFrom">The IEP before it, when its placement, services and accommodations came from there; null when they did not.</param>
/// <param name="CarriedOver">Only on a Draft that was prepared from another IEP, and only for who may change it.</param>
/// <param name="CanPrepareNext">The caller prepares the next IEP from it: it is Active, and the student has no Draft and did not leave.</param>
/// <param name="CanReopen">The caller makes it Active again: it ended after it was Active, no other IEP is Active, and the student did not
/// leave.</param>
/// <param name="CanDelete">The caller deletes it: it is a Draft, and has no attachment or review.</param>
/// <param name="Progress">Over all its objectives; null while it is a Draft.</param>
public sealed record IepItem(
    Guid Id,
    IepStudent Student,
    string Status,
    Guid EducationalDiagnosisId,
    DateTimeOffset CreatedAt,
    DateOnly ActivateBy,
    DateOnly? StartDate,
    DateOnly? EndDate,
    int AgeInMonths,
    IepAgeRange? AgeRange,
    IepEntry Template,
    DateTimeOffset? SetUpAt,
    IepSettingsItem Settings,
    IReadOnlyList<IepGoalItem> AcademicServices,
    IReadOnlyList<IepGoalItem> SkillServices,
    IReadOnlyList<IepPresentLevelItem> PresentLevel,
    string? FamilyPriorities,
    string? StudentViews,
    IReadOnlyList<IepCareTeamMember> CareTeam,
    IReadOnlyList<IepRequiredSpecialization> RequiredSpecializations,
    IepServices Services,
    IepAccommodations Accommodations,
    IepPlacementItem? Placement,
    IReadOnlyList<IepSessionFormItem> SessionForms,
    IepFileItem? ClassTimetable,
    IReadOnlyList<IepFileItem>? EarlierClassTimetables,
    IepOptionalSections Sections,
    IepTeamMeetingItem? TeamMeeting,
    IepReviews Reviews,
    IepGuardianView? GuardianView,
    bool CanEdit,
    bool CanSwitchTemplate,
    bool CanActivate,
    bool CanAddObjective,
    IepEnding? Ending,
    IepEndItem? Ended,
    bool CanChangeEndDate,
    bool CanComplete,
    bool CanCancel,
    bool CanPrint,
    bool CanStartReDiagnosis,
    IepPreparedFrom? PreparedFrom,
    IepCarriedOver? CarriedOver,
    bool CanPrepareNext,
    bool CanReopen,
    bool CanDelete,
    IepProgressAverage? Progress,
    uint Version);

/// <summary>A name in both languages, or a <paramref name="Value"/> that is the same in both.</summary>
public sealed record IepHistoryValue(string? Value, string? Ar, string? En);

/// <param name="Before">Null for none, like <paramref name="After"/>.</param>
/// <param name="Of">What the field belongs to when an IEP can have several: the domain of a present level, the performance of an
/// objective, the service, the accommodation, the entry of an optional section, or the date of a review. A goal or a person within a review has
/// the date after the name, in brackets. Null for the other fields.</param>
public sealed record IepHistoryChange(string Field, IepHistoryValue? Before, IepHistoryValue? After, IepHistoryValue? Of);

/// <param name="Kind"><c>Created</c>: the Draft was made when this person approved the diagnosis, or because they asked for it. The others are edits:
/// <c>AgeRangeChosen</c>, <c>TemplateSwitched</c>, <c>SetUp</c>, <c>SettingsChanged</c>, <c>PresentLevelChanged</c>,
/// <c>FamilyPrioritiesChanged</c>, <c>StudentViewsChanged</c>, <c>PresentLevelAdded</c>, <c>ObjectiveAdded</c>, <c>ObjectiveChanged</c>,
/// <c>ResponsibleChanged</c>, <c>BaselineCorrected</c>, <c>ObjectiveStopped</c>, <c>PendingObjectiveWritten</c>, <c>PendingObjectiveChanged</c>,
/// <c>PendingObjectiveApproved</c>, <c>PendingObjectiveRejected</c>, <c>ObjectiveRemoved</c>, <c>SessionServiceAdded</c>,
/// <c>SessionServiceChanged</c>, <c>SessionServiceEnded</c>, <c>SessionServiceRemoved</c>, <c>ServiceProviderChanged</c>, <c>SupportServiceAdded</c>,
/// <c>SupportServiceChanged</c>, <c>SupportServiceEnded</c>, <c>SupportServiceRemoved</c>, <c>StaffMedicalNoteChanged</c>, <c>MedicationsChanged</c>,
/// <c>AccommodationAdded</c>, <c>AccommodationChanged</c>, <c>AccommodationRemoved</c>, <c>PlacementChosen</c>, <c>SessionFormAdded</c>,
/// <c>SessionFormRemoved</c>, <c>ClassTimetableAttached</c>, <c>SectionAdded</c>, <c>SectionRemoved</c>, <c>BehaviourAdded</c>,
/// <c>BehaviourChanged</c>, <c>BehaviourRemoved</c>, <c>TransitionPlanChanged</c>, <c>TransitionPlanRemoved</c>, <c>TransitionActionAdded</c>,
/// <c>TransitionActionChanged</c>, <c>TransitionActionRemoved</c>, <c>FamilyRoleChanged</c>, <c>FamilyPracticeAdded</c>,
/// <c>FamilyPracticeChanged</c>, <c>FamilyPracticeRemoved</c>, <c>ConsultationAdded</c>, <c>ConsultationChanged</c>,
/// <c>ConsultationRemoved</c>, <c>Activated</c>, <c>GuardianViewChanged</c>, <c>TeamMeetingRecorded</c>, <c>MeetingCopyAttached</c>,
/// <c>ReviewRecorded</c>, <c>ReviewCorrected</c>, <c>ReviewRemoved</c>, <c>ReviewViewWritten</c>, <c>ReviewFileAttached</c>,
/// <c>EndDateChanged</c>, <c>Completed</c>, <c>Cancelled</c>, <c>ObjectivesCarriedOver</c>, which has no changes in it when none went on,
/// <c>Reopened</c>, <c>ExtraSessionAdded</c>, <c>PlannedDateChanged</c>, <c>SessionStarted</c>, <c>SessionStartUndone</c>, <c>SessionRecorded</c>,
/// <c>SessionSigned</c>, <c>SessionCompleted</c>, <c>ReportCreated</c>, <c>ReportCommentChanged</c>, <c>ReportNoteChanged</c>, <c>ReportDiscarded</c>,
/// <c>ReportPublished</c>, <c>ReportOpened</c>, <c>ReportPrepared</c>, <c>ReportNewVersion</c>, <c>ReportWithdrawn</c>,
/// <c>ReportDiscardedBySystem</c>, <c>ReviewFlagAnswered</c> and <c>ReviewFlagDismissed</c>. The last two name the <c>reviewFlag</c> by its kind and have the
/// <c>note</c>, and an <c>ObjectiveChanged</c> that answers a flag names it too. Those of
/// a report, but for <c>ReportPublished</c> and <c>ReportOpened</c>, are only for who reads a Draft of one. A corrected baseline, a stop, a rejection, a cancel, a reopening, and a report
/// that was discarded or withdrawn have their <c>reason</c>. What the system rejected or discarded has a <c>reasonCode</c>. <c>MedicationsChanged</c> has no changes in it.</param>
/// <param name="By">The person who really acted; null when the system did, and of a <c>ReportOpened</c> when the account of the guardian was erased since.</param>
public sealed record IepHistoryItem(Guid Id, string Kind, IepPerson? By, DateTimeOffset At, IReadOnlyList<IepHistoryChange> Changes);

/// <summary>Every IEP of the student, the newest first.</summary>
public sealed record ListStudentIepsQuery(Guid StudentId) : IQuery<IReadOnlyList<IepSummary>>;

public sealed record GetIepQuery(Guid Id) : IQuery<IepItem>;

/// <summary>The newest first.</summary>
public sealed record GetIepHistoryQuery(Guid Id, int Page = 1, int PageSize = 20) : IQuery<PageResponse<IepHistoryItem>>;
