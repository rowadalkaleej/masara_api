using BuildingBlocks.Messaging;

namespace Diagnosis.Contracts.Evaluations;

// Diagnosis plan A6 (R6, E1–E6, E9) and A7 (parents). Type is Initial, Periodic or Final; Status is InProgress,
// Submitted, Approved or Cancelled; a section's Status is Open, Submitted or Returned; ResultState is Scored,
// NotAssessed or NotApplicable; Decision is AddToIep, Monitor or NoAction; ParentVisibility is None, Summary or
// SummaryAndPoints.

public sealed record EvaluationListItem(
    Guid Id, Guid StudentId, string Type, string Status, DateTimeOffset StartedAt, Guid? StartedBy, DateTimeOffset? ApprovedAt, int ItemCount,
    int WeakCount, int SectionCount, int SubmittedSections);

public sealed record AnswerDto(string? ResultState, int? Level, decimal? Number, string? Note);

public sealed record EvaluationItemDto(
    Guid Id, Guid SectionId, Guid SkillId, int SkillRevision, string SkillCode, string NameAr, string NameEn, string? ObservableBehaviorAr,
    string? ObservableBehaviorEn, Guid HeadingId, string HeadingNameAr, string HeadingNameEn, Guid? ScaleId, int? ScaleRevision, string? ScaleCode,
    IReadOnlyList<Metrics.ScaleLevelItem> Levels, decimal? Threshold, bool HigherIsBetter, string Respondent, bool Required, bool IsCore,
    IReadOnlyList<Guid> SourceDiagnosisIds, AnswerDto? Staff, AnswerDto? Parent, DateTimeOffset? ParentAnsweredAt, bool IsWeak, string? Decision,
    int? Priority, string? DecisionNote, int? PreviousLevel, decimal? PreviousNumber);

public sealed record EvaluationSectionDto(
    Guid Id, string Discipline, Guid? SubjectId, Guid? AssigneeId, string? AssigneeName, string Status, string? Strengths, string? Weaknesses,
    string? ReturnReason, DateTimeOffset? SubmittedAt, int ItemCount, int AnsweredCount, bool CanFill);

public sealed record EvaluationDetails(
    Guid Id, Guid StudentId, Guid BranchId, Guid? AcademicYearId, string Type, string Status, Guid? PreviousEvaluationId, string? Reason,
    string? Summary, string ParentVisibility, bool ParentQuestionnaireOpen, DateTimeOffset StartedAt, Guid? StartedBy, DateTimeOffset? SubmittedAt,
    DateTimeOffset? ApprovedAt, Guid? ApprovedBy, IReadOnlyList<EvaluationSectionDto> Sections, IReadOnlyList<EvaluationItemDto> Items,
    bool CanManage, bool CanApprove, uint Version);

public sealed record ListEvaluationsQuery(Guid StudentId) : IQuery<IReadOnlyList<EvaluationListItem>>;

public sealed record GetEvaluationQuery(Guid Id) : IQuery<EvaluationDetails>;

public sealed record StartEvaluationCommand(Guid StudentId, string Type, string? Reason = null) : ICommand<EvaluationDetails>;

public sealed record AddEvaluationItemCommand(Guid Id, Guid SkillId, Guid? ScaleId, string Discipline, Guid? SubjectId = null, string Respondent = "Staff",
    decimal? Threshold = null, bool HigherIsBetter = true) : ICommand<EvaluationDetails>;

public sealed record RemoveEvaluationItemCommand(Guid Id, Guid ItemId, string? Reason) : ICommand<EvaluationDetails>;

public sealed record AssignSectionCommand(Guid Id, Guid SectionId, Guid? AssigneeId) : ICommand<EvaluationDetails>;

public sealed record AnswerInput(Guid ItemId, string? ResultState, int? Level, decimal? Number, string? Note);

/// <summary>Saves the assignee's (or the supervisor's) answers and the section texts as a draft.</summary>
public sealed record SaveSectionCommand(Guid Id, Guid SectionId, IReadOnlyList<AnswerInput> Answers, string? Strengths, string? Weaknesses)
    : ICommand<EvaluationDetails>;

public sealed record SubmitSectionCommand(Guid Id, Guid SectionId) : ICommand<EvaluationDetails>;

public sealed record ReturnSectionCommand(Guid Id, Guid SectionId, string Reason) : ICommand<EvaluationDetails>;

public sealed record DecisionInput(Guid ItemId, string Decision, int? Priority, string? Note);

public sealed record SetDecisionsCommand(Guid Id, IReadOnlyList<DecisionInput> Decisions, string? Summary) : ICommand<EvaluationDetails>;

public sealed record ApproveEvaluationCommand(Guid Id, string ParentVisibility, string? Summary, uint? ExpectedVersion) : ICommand<EvaluationDetails>;

public sealed record CancelEvaluationCommand(Guid Id, string? Reason) : ICommand<EvaluationDetails>;

public sealed record ComparisonRow(
    Guid SkillId, string NameAr, string NameEn, Guid HeadingId, string HeadingNameAr, string HeadingNameEn, int? PreviousLevel, decimal? PreviousNumber,
    bool? PreviousAtMastery, int? Level, decimal? Number, bool? AtMastery);

public sealed record HeadingShare(Guid HeadingId, string NameAr, string NameEn, int Items, int PreviousAtMastery, int AtMastery);

public sealed record EvaluationComparison(Guid EvaluationId, Guid? PreviousEvaluationId, IReadOnlyList<ComparisonRow> Rows, IReadOnlyList<HeadingShare> Headings);

public sealed record GetComparisonQuery(Guid Id) : IQuery<EvaluationComparison>;

public sealed record EvaluationTask(
    Guid EvaluationId, Guid SectionId, Guid StudentId, string StudentNumber, string StudentNameAr, string? StudentNameEn, string Type, string Discipline,
    string Status, int ItemCount, int AnsweredCount, DateTimeOffset StartedAt);

/// <summary>The open sections assigned to the caller (the "My evaluation tasks" page).</summary>
public sealed record MyEvaluationTasksQuery : IQuery<IReadOnlyList<EvaluationTask>>;

// ---------------------------------------------------------------- parents (A7, E1, E6)

public sealed record ChildDiagnosisItem(Guid DiagnosisId, string NameAr, string NameEn, bool IsPrimary);

public sealed record ChildDiagnosesQuery(Guid StudentId) : IQuery<IReadOnlyList<ChildDiagnosisItem>>;

public sealed record QuestionnaireItem(
    Guid ItemId, string NameAr, string NameEn, string? ObservableBehaviorAr, string? ObservableBehaviorEn, string HeadingNameAr, string HeadingNameEn,
    IReadOnlyList<Metrics.ScaleLevelItem> Levels, AnswerDto? Answer);

public sealed record Questionnaire(Guid EvaluationId, Guid StudentId, string Type, bool Open, DateTimeOffset StartedAt, IReadOnlyList<QuestionnaireItem> Items);

public sealed record ChildQuestionnairesQuery(Guid StudentId) : IQuery<IReadOnlyList<Questionnaire>>;

public sealed record SaveQuestionnaireCommand(Guid StudentId, Guid EvaluationId, IReadOnlyList<AnswerInput> Answers) : ICommand<Questionnaire>;

public sealed record SharedPoint(string NameAr, string NameEn, string HeadingNameAr, string HeadingNameEn, string? LevelNameAr, string? LevelNameEn, string Decision);

public sealed record SharedEvaluation(Guid EvaluationId, string Type, DateTimeOffset ApprovedAt, string Visibility, string? Summary, IReadOnlyList<SharedPoint> Points);

public sealed record ChildEvaluationsQuery(Guid StudentId) : IQuery<IReadOnlyList<SharedEvaluation>>;
