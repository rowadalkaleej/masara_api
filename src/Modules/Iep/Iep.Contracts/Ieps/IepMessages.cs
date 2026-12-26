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
public sealed record IepPointItem(
    Guid Id, Guid SkillItemId, string NameAr, string NameEn, string Type, IepText? Unit, decimal? Target, string? Direction, int? Rating, decimal? Value,
    bool? IsYes, DateOnly? ScoredOn, bool IsStrength, int? Priority, IepPerson Author);

/// <param name="MeasurementType"><c>Rating</c>, <c>Quantity</c> or <c>PercentCorrect</c>. The baseline and the target are in
/// it.</param>
/// <param name="Baseline">Null when the diagnosis has no score that can be read in this measure.</param>
/// <param name="BaselineOn">The day of the score.</param>
/// <param name="Responsible">Null when nobody is.</param>
/// <param name="Points">What it covers, at least one.</param>
public sealed record IepObjectiveItem(
    Guid Id,
    Guid CatalogObjectiveId,
    IepText Performance,
    IepText Condition,
    IepText Criterion,
    string MeasurementType,
    IepText? Unit,
    string? Direction,
    decimal? Baseline,
    DateOnly? BaselineOn,
    decimal? Target,
    IepMasteryRule MasteryRule,
    int? Priority,
    IepPerson? Responsible,
    IepEntry? SuggestedStrategy,
    IepText? SuggestedFamilyActivity,
    IReadOnlyList<IepPointItem> Points);

/// <param name="Subject">Only of a goal of the Academic domain; null there while no objective gives it one.</param>
/// <param name="PointsWithoutObjective">The points of the goal that no objective covers yet.</param>
public sealed record IepGoalItem(
    Guid Id, IepEntry Domain, IepEntry? Subject, IReadOnlyList<IepObjectiveItem> Objectives, IReadOnlyList<IepPointItem> PointsWithoutObjective);

/// <summary>Strengths and needs in one domain, a line for each.</summary>
public sealed record IepPresentLevelItem(Guid Id, IepEntry Domain, IepText Strengths, IepText Needs);

/// <param name="HasAccess">False for someone who no longer works as a teacher or specialist in the student's branch.</param>
/// <param name="IsOutsideSpecialization">They hold none of the required specializations. False for everyone while nothing is
/// required.</param>
/// <param name="ResponsibleFor">How many objectives of this IEP they are responsible for.</param>
public sealed record IepCareTeamMember(IepPerson User, bool HasAccess, bool IsOutsideSpecialization, int ResponsibleFor);

/// <param name="IsCovered">A care team member with access holds it. When nobody does it is a warning: it blocks nothing.</param>
public sealed record IepRequiredSpecialization(IepEntry Specialization, bool IsCovered);

/// <summary>An IEP in the list of its student.</summary>
/// <param name="Status"><c>Draft</c>, <c>Active</c>, <c>Completed</c> or <c>Cancelled</c>.</param>
public sealed record IepSummary(Guid Id, string Status, DateTimeOffset CreatedAt, DateOnly ActivateBy, IepAgeRange? AgeRange, IepEntry Template);

/// <summary>The whole IEP, as its reader may see it.</summary>
/// <param name="ActivateBy">A reminder: nothing is blocked before or after it.</param>
/// <param name="AgeInMonths">The student's age on the day the IEP was made.</param>
/// <param name="AgeRange">Null when the age is in no Age range.</param>
/// <param name="SetUpAt">When a Supervisor pressed start on the first screen; null until then.</param>
/// <param name="AcademicServices">The goals of the Academic domain, by subject.</param>
/// <param name="SkillServices">The goals of the other domains, by domain.</param>
/// <param name="CanEdit">The caller changes this IEP, in the status it has now.</param>
/// <param name="CanSwitchTemplate">The caller gives it another template: only while it is a Draft.</param>
public sealed record IepItem(
    Guid Id,
    IepStudent Student,
    string Status,
    Guid EducationalDiagnosisId,
    DateTimeOffset CreatedAt,
    DateOnly ActivateBy,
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
    bool CanEdit,
    bool CanSwitchTemplate,
    uint Version);

/// <summary>A name in both languages, or a <paramref name="Value"/> that is the same in both.</summary>
public sealed record IepHistoryValue(string? Value, string? Ar, string? En);

/// <param name="Before">Null for none, like <paramref name="After"/>.</param>
/// <param name="Of">What the field belongs to when an IEP can have several: the domain of a present level, the service, or the
/// objective that got another responsible person. Null for the other fields.</param>
public sealed record IepHistoryChange(string Field, IepHistoryValue? Before, IepHistoryValue? After, IepHistoryValue? Of);

/// <param name="Kind"><c>Created</c>: the system made the Draft when this person approved the diagnosis. The others are edits:
/// <c>AgeRangeChosen</c>, <c>TemplateSwitched</c>, <c>SetUp</c>, <c>SettingsChanged</c>, <c>PresentLevelChanged</c>,
/// <c>FamilyPrioritiesChanged</c>, <c>StudentViewsChanged</c>, <c>SessionServiceAdded</c>, <c>SessionServiceChanged</c>,
/// <c>SessionServiceEnded</c>, <c>ServiceProviderChanged</c>, <c>ObjectivesHandedOver</c>, <c>SupportServiceAdded</c>,
/// <c>SupportServiceChanged</c>, <c>SupportServiceEnded</c>, <c>StaffMedicalNoteChanged</c> and <c>MedicationsChanged</c>, which has no
/// changes in it.</param>
/// <param name="By">The person who really acted.</param>
public sealed record IepHistoryItem(Guid Id, string Kind, IepPerson By, DateTimeOffset At, IReadOnlyList<IepHistoryChange> Changes);

/// <summary>Every IEP of the student, the newest first.</summary>
public sealed record ListStudentIepsQuery(Guid StudentId) : IQuery<IReadOnlyList<IepSummary>>;

public sealed record GetIepQuery(Guid Id) : IQuery<IepItem>;

/// <summary>The newest first.</summary>
public sealed record GetIepHistoryQuery(Guid Id, int Page = 1, int PageSize = 20) : IQuery<PageResponse<IepHistoryItem>>;
