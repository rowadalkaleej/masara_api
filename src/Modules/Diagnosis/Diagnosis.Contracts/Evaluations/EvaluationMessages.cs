using BuildingBlocks.Messaging;

namespace Diagnosis.Contracts.Evaluations;

// Diagnosis plan A6 (R6, E1–E6, E9) and A7 (parents), revision 2: the type is one of the editable evaluation types (its
// Purpose is Initial, Review or Other); items are rated 0–10 (Score) or are quantities (Number, in Unit); a staff
// score below the evaluation's WeakBelow line is a weak point. Status is InProgress, Submitted, Approved or Cancelled; a section's Status is Open, Submitted or Returned; ResultState is Scored,
// NotAssessed or NotApplicable; Decision is AddToIep, Monitor or NoAction; ParentVisibility is None, Summary or
// SummaryAndPoints.

public sealed record EvaluationListItem(
    Guid Id, Guid StudentId, Guid TypeId, string TypeNameAr, string TypeNameEn, string Purpose, string Status, DateTimeOffset StartedAt, Guid? StartedBy, DateTimeOffset? ApprovedAt, int ItemCount,
    int WeakCount, int SectionCount, int SubmittedSections);

public sealed record AnswerDto(string? ResultState, int? Score, decimal? Number, string? Note);

public sealed record EvaluationItemDto(
    Guid Id, Guid SectionId, Guid SkillId, int SkillRevision, string SkillCode, string NameAr, string NameEn, string? ObservableBehaviorAr,
    string? ObservableBehaviorEn, Guid HeadingId, string HeadingNameAr, string HeadingNameEn, Guid? DomainId, string? Unit, decimal? Threshold,
    bool HigherIsBetter, string Respondent, bool Required, bool IsCore, IReadOnlyList<Guid> SourceDiagnosisIds, AnswerDto? Staff, AnswerDto? Parent,
    DateTimeOffset? ParentAnsweredAt, bool IsWeak, string? Decision, int? Priority, string? DecisionNote, int? PreviousScore, decimal? PreviousNumber);

/// <summary>The average staff score of rated items (a domain, a skill area or a section) and its percentage of 10.</summary>
public sealed record ScoreSummary(Guid Id, string NameAr, string NameEn, int Rated, decimal? Average, decimal? Percent, int Weak);

public sealed record EvaluationSectionDto(
    Guid Id, Guid DisciplineId, string DisciplineCode, string DisciplineNameAr, string DisciplineNameEn, bool NeedsSubject, Guid? SubjectId, Guid? AssigneeId, string? AssigneeName, string Status, string? Strengths, string? Weaknesses,
    string? ReturnReason, DateTimeOffset? SubmittedAt, int ItemCount, int AnsweredCount, bool CanFill);

public sealed record EvaluationDetails(
    Guid Id, Guid StudentId, Guid BranchId, Guid? AcademicYearId, Guid TypeId, string TypeNameAr, string TypeNameEn, string Purpose, string Status,
    Guid? PreviousEvaluationId, string? Reason, string? Summary, string ParentVisibility, bool ParentQuestionnaireOpen, DateTimeOffset StartedAt,
    Guid? StartedBy, DateTimeOffset? SubmittedAt, DateTimeOffset? ApprovedAt, Guid? ApprovedBy, int WeakBelow, IReadOnlyList<Lookups.RatingLevelItem> Rating,
    IReadOnlyList<EvaluationSectionDto> Sections, IReadOnlyList<EvaluationItemDto> Items, IReadOnlyList<ScoreSummary> Domains,
    IReadOnlyList<ScoreSummary> SkillAreas, IReadOnlyList<ScoreSummary> SectionScores, bool CanManage, bool CanApprove, uint Version);

public sealed record ListEvaluationsQuery(Guid StudentId) : IQuery<IReadOnlyList<EvaluationListItem>>;

public sealed record GetEvaluationQuery(Guid Id) : IQuery<EvaluationDetails>;

public sealed record StartEvaluationCommand(Guid StudentId, Guid TypeId, string? Reason = null) : ICommand<EvaluationDetails>;

public sealed record AddEvaluationItemCommand(Guid Id, Guid SkillId, Guid? DisciplineId = null, Guid? SubjectId = null, string Respondent = "Staff",
    string? Unit = null, decimal? Threshold = null, bool HigherIsBetter = true) : ICommand<EvaluationDetails>;

public sealed record RemoveEvaluationItemCommand(Guid Id, Guid ItemId, string? Reason) : ICommand<EvaluationDetails>;

public sealed record AssignSectionCommand(Guid Id, Guid SectionId, Guid? AssigneeId) : ICommand<EvaluationDetails>;

public sealed record AnswerInput(Guid ItemId, string? ResultState, int? Score, decimal? Number, string? Note);

/// <summary>Saves the assignee's (or the supervisor's) answers and the section texts as a draft.</summary>
public sealed record SaveSectionCommand(Guid Id, Guid SectionId, IReadOnlyList<AnswerInput> Answers, string? Strengths, string? Weaknesses)
    : ICommand<EvaluationDetails>;

public sealed record SubmitSectionCommand(Guid Id, Guid SectionId) : ICommand<EvaluationDetails>;

public sealed record ReturnSectionCommand(Guid Id, Guid SectionId, string Reason) : ICommand<EvaluationDetails>;

public sealed record DecisionInput(Guid ItemId, string Decision, int? Priority, string? Note);

/// <summary>Q2: the supervisor moves this evaluation's weak-point line (1–10) before approving it.</summary>
public sealed record SetEvaluationWeakBelowCommand(Guid Id, int WeakBelow) : ICommand<EvaluationDetails>;

public sealed record SetDecisionsCommand(Guid Id, IReadOnlyList<DecisionInput> Decisions, string? Summary, uint? ExpectedVersion = null) : ICommand<EvaluationDetails>;

public sealed record ApproveEvaluationCommand(Guid Id, string ParentVisibility, string? Summary, uint? ExpectedVersion) : ICommand<EvaluationDetails>;

public sealed record CancelEvaluationCommand(Guid Id, string? Reason) : ICommand<EvaluationDetails>;

/// <summary>A skill in both evaluations; <c>AtMastery</c> = at or above each evaluation's weak-point line.</summary>
public sealed record ComparisonRow(
    Guid SkillId, string NameAr, string NameEn, Guid HeadingId, string HeadingNameAr, string HeadingNameEn, int? PreviousScore, decimal? PreviousNumber,
    bool? PreviousAtMastery, int? Score, decimal? Number, bool? AtMastery);

public sealed record HeadingShare(
    Guid HeadingId, string NameAr, string NameEn, int Items, int PreviousAtMastery, int AtMastery, decimal? PreviousAverage, decimal? Average);

public sealed record EvaluationComparison(Guid EvaluationId, Guid? PreviousEvaluationId, IReadOnlyList<ComparisonRow> Rows, IReadOnlyList<HeadingShare> Headings);

public sealed record GetComparisonQuery(Guid Id) : IQuery<EvaluationComparison>;

public sealed record EvaluationTask(
    Guid EvaluationId, Guid SectionId, Guid StudentId, string StudentNumber, string StudentNameAr, string? StudentNameEn, string TypeNameAr,
    string TypeNameEn, string DisciplineNameAr, string DisciplineNameEn, string Status, int ItemCount, int AnsweredCount, DateTimeOffset StartedAt);

/// <summary>The open sections assigned to the caller (the "My evaluation tasks" page).</summary>
public sealed record MyEvaluationTasksQuery : IQuery<IReadOnlyList<EvaluationTask>>;

// ---------------------------------------------------------------- parents (A7, E1, E6)

public sealed record ChildDiagnosisItem(Guid DiagnosisId, string NameAr, string NameEn, bool IsPrimary);

public sealed record ChildDiagnosesQuery(Guid StudentId) : IQuery<IReadOnlyList<ChildDiagnosisItem>>;

public sealed record QuestionnaireItem(
    Guid ItemId, string NameAr, string NameEn, string? ObservableBehaviorAr, string? ObservableBehaviorEn, string HeadingNameAr, string HeadingNameEn,
    string? Unit, AnswerDto? Answer);

public sealed record Questionnaire(
    Guid EvaluationId, Guid StudentId, string TypeNameAr, string TypeNameEn, bool Open, DateTimeOffset StartedAt, IReadOnlyList<Lookups.RatingLevelItem> Rating,
    IReadOnlyList<QuestionnaireItem> Items);

public sealed record ChildQuestionnairesQuery(Guid StudentId) : IQuery<IReadOnlyList<Questionnaire>>;

public sealed record SaveQuestionnaireCommand(Guid StudentId, Guid EvaluationId, IReadOnlyList<AnswerInput> Answers) : ICommand<Questionnaire>;

public sealed record SharedPoint(string NameAr, string NameEn, string HeadingNameAr, string HeadingNameEn, int? Score, decimal? Number, string? Unit, string Decision);

public sealed record SharedEvaluation(
    Guid EvaluationId, string TypeNameAr, string TypeNameEn, DateTimeOffset ApprovedAt, string Visibility, string? Summary, IReadOnlyList<SharedPoint> Points);

public sealed record ChildEvaluationsQuery(Guid StudentId) : IQuery<IReadOnlyList<SharedEvaluation>>;
