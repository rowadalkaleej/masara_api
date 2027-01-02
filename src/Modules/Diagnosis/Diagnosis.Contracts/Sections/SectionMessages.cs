using BuildingBlocks.Messaging;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.MedicalDiagnoses;

namespace Diagnosis.Contracts.Sections;

/// <summary>A diagnosis section on the page of its educational diagnosis. <see cref="State"/>: <c>Open</c>, <c>Returned</c>
/// or <c>Signed</c>. <see cref="Assignee"/> null: the Supervisors fill it. <see cref="NeedsReassign"/>: it is not signed, the
/// diagnosis is open and the assignee is no longer on the care team. <see cref="CanFill"/>: the caller may fill and sign it
/// now. An item that is not assessed is answered; a note alone is not an answer. <see cref="ReturnReason"/> is there while it is Returned.
/// <see cref="IsHiddenFromGuardian"/>: the section itself; one of a hidden diagnosis is hidden without it.</summary>
public sealed record SectionSummary(
    Guid Id,
    CatalogName Discipline,
    string State,
    DiagnosisActor? Assignee,
    bool NeedsReassign,
    bool IsFromOutsideReport,
    int Answered,
    int ItemCount,
    string? ReturnReason,
    DiagnosisActor? SignedBy,
    DateTimeOffset? SignedAt,
    bool CanFill,
    bool IsHiddenFromGuardian);

/// <summary>The report of an outside centre. <see cref="FileName"/> and <see cref="SizeBytes"/> are null for a reader who may
/// not open it.</summary>
public sealed record SectionOutsideReport(
    string CentreName, string? FileName, string ContentType, long? SizeBytes, DiagnosisActor AddedBy, DateTimeOffset AddedAt);

public sealed record ToolScoreItem(string Name, string Value);

/// <summary>A tool applied on a date. Evidence only: nothing is computed from its scores.</summary>
public sealed record ToolResultItem(CatalogName Tool, DateOnly AppliedOn, IReadOnlyList<ToolScoreItem> Scores);

public sealed record UnitName(string? Ar, string? En);

/// <summary>A skill item as the catalog had it when it was put on the section, with its answer. <see cref="Type"/>:
/// <c>Rating</c>, <c>Quantity</c> or <c>YesNo</c>. <see cref="Direction"/>: <c>HigherIsBetter</c>, <c>LowerIsBetter</c> or
/// null. <see cref="Answer"/>, on a <c>YesNo</c> item only: <c>Yes</c>, <c>No</c>, <c>NotAssessed</c> or null.
/// <see cref="IsAboveAge"/>: it is for children older than the student was when the diagnosis started; it is filled like the
/// others and counts in no percentage. <see cref="ChecklistSection"/>, null on an item that came from no checklist, is one of
/// the sections of that checklist in <see cref="SectionDetails.Checklists"/>; an item of two checklists shows the one added last,
/// and counts in both. <see cref="IsWeakPoint"/>: worked out from the
/// saved answer and the line in force, never stored. <see cref="Proposal"/>: of the last signature, also while the section is
/// returned; null on a weak point that came only with a later change of the line. <see cref="Decision"/>: once the diagnosis is
/// approved, beside the proposal, which stays as it was. <see cref="Earlier"/>, in a re-diagnosis only: null when the item had no
/// answer in the diagnosis before it. <see cref="SessionResults"/>, in an open re-diagnosis only: null when there is none.</summary>
public sealed record SectionItem(
    Guid Id,
    Guid SkillItemId,
    string NameAr,
    string NameEn,
    string Type,
    CatalogName SkillArea,
    UnitName? Unit,
    decimal? Target,
    string? Direction,
    int? Rating,
    decimal? Value,
    string? Answer,
    string? Note,
    bool IsNoteInternal,
    int? AgeFromMonths,
    int? AgeToMonths,
    bool IsAboveAge,
    Guid? ChecklistId,
    ChecklistName? ChecklistSection,
    bool IsWeakPoint,
    Proposal? Proposal,
    ConfirmedDecision? Decision,
    EarlierResult? Earlier,
    LinkedSessionResults? SessionResults);

/// <summary>What an item came to in the approved diagnosis that a re-diagnosis started from. Read only, and it counts for nothing
/// in the new one. <see cref="Type"/>, <see cref="Unit"/>, <see cref="Target"/> and <see cref="Direction"/> are what it asked
/// then, as on a <see cref="SectionItem"/>: a new version of its checklist can ask something else. <see cref="Date"/>: the day its
/// section was signed, at the school.</summary>
public sealed record EarlierResult(
    string Type, UnitName? Unit, decimal? Target, string? Direction, int? Rating, decimal? Value, string? Answer, bool IsWeakPoint, DateOnly Date);

/// <summary>What the signer of the section proposed for an item. <see cref="Decision"/>: <c>AddToIep</c>, <c>Monitor</c> or
/// <c>NoAction</c>. <see cref="Priority"/>: 1 comes first; null only for a strength.</summary>
public sealed record Proposal(string Decision, int? Priority, string? Note, bool IsNoteInternal, DiagnosisActor ProposedBy, DateTimeOffset ProposedAt);

/// <summary>What the Supervisor confirmed for an item when they approved the diagnosis. <see cref="Decision"/>: <c>AddToIep</c>,
/// <c>Monitor</c> or <c>NoAction</c>. <see cref="Priority"/>: null only for a strength, and where nothing is done.</summary>
public sealed record ConfirmedDecision(string Decision, int? Priority, string? Note, bool IsNoteInternal, DiagnosisActor ConfirmedBy, DateTimeOffset ConfirmedAt);

/// <summary>What the form starts with for a weak point that came from a checklist. <see cref="Decision"/>: <c>AddToIep</c> or
/// <c>Monitor</c>. <see cref="Priority"/>: the place of its skill area, 1 for the lowest percentage.</summary>
public sealed record DefaultItemProposal(Guid ItemId, string Decision, int Priority);

/// <summary>The name of a checklist, or of a section of one.</summary>
public sealed record ChecklistName(string Ar, string En);

/// <summary>A section of a checklist. <see cref="Percentage"/> is exact, from 0 to 100, and null when there is nothing to
/// count: it leaves out the items above the student's age, those not assessed and those without an answer.</summary>
public sealed record ChecklistSectionResult(ChecklistName Name, decimal? Percentage);

/// <summary>A skill area over all the checklists of the diagnosis section, counted in the same way.</summary>
public sealed record SkillAreaResult(CatalogName SkillArea, decimal? Percentage);

/// <summary>A checklist on a diagnosis section, in the version the diagnosis started with.</summary>
public sealed record SectionChecklistResult(
    Guid ChecklistId, ChecklistName Name, int VersionNumber, DiagnosisActor AddedBy, DateTimeOffset AddedAt, IReadOnlyList<ChecklistSectionResult> Sections);

/// <summary>What the ratings <see cref="From"/> to <see cref="To"/> mean: of a signed section as the catalog said when it was signed,
/// otherwise as it says now.</summary>
public sealed record SectionRatingMeaning(int From, int To, string NameAr, string NameEn);

/// <summary>A diagnosis section with everything written in it. The return fields are there while it is <c>Returned</c>.
/// <see cref="WeakPointLine"/> is the one in force for the diagnosis. <see cref="Version"/> is the <c>If-Match</c> token; a
/// change of the line leaves it as it is. <see cref="EarlierRatingMeanings"/>: the wording for the <see cref="SectionItem.Earlier"/>
/// results, that of the same section in the previous diagnosis; null when no item has one.</summary>
public sealed record SectionDetails(
    Guid Id,
    Guid EducationalDiagnosisId,
    string DiagnosisState,
    DiagnosisStudent Student,
    CatalogName Discipline,
    string State,
    DiagnosisActor? Assignee,
    DateTimeOffset? AssignedAt,
    bool NeedsReassign,
    string? ReturnReason,
    DiagnosisActor? ReturnedBy,
    DateTimeOffset? ReturnedAt,
    DiagnosisActor? SignedBy,
    DateTimeOffset? SignedAt,
    SectionOutsideReport? OutsideReport,
    string? Observations,
    string? Strengths,
    string? Needs,
    string? Note,
    bool IsNoteInternal,
    IReadOnlyList<ToolResultItem> Tools,
    IReadOnlyList<SectionItem> Items,
    IReadOnlyList<SectionRatingMeaning> RatingMeanings,
    IReadOnlyList<SectionRatingMeaning>? EarlierRatingMeanings,
    IReadOnlyList<SectionChecklistResult> Checklists,
    IReadOnlyList<SkillAreaResult> SkillAreas,
    int WeakPointLine,
    IReadOnlyList<DefaultItemProposal> DefaultProposals,
    bool CanFill,
    bool CanEditItems,
    bool CanReturn,
    bool CanAssign,
    bool CanCompleteFromOutsideReport,
    bool CanOpenOutsideReport,
    bool IsHiddenFromGuardian,
    uint Version);

/// <param name="IsSuggested">Linked to a Current medical diagnosis of the student, or to the category of their latest approved
/// diagnosis.</param>
public sealed record SectionOption(CatalogName Discipline, bool IsSuggested);

/// <param name="Matches">One of their specializations is among those the student requires.</param>
/// <param name="IsMember">Already on the care team.</param>
public sealed record SectionAssignee(DiagnosisActor User, IReadOnlyList<CatalogName> Specializations, bool Matches, bool IsMember);

public sealed record SectionItemOption(Guid SkillItemId, string NameAr, string NameEn, string Type, CatalogName SkillArea);

/// <param name="VersionNumber">The version the section would take.</param>
public sealed record SectionChecklistOption(Guid ChecklistId, string NameAr, string NameEn, int VersionNumber, int ItemCount);

/// <param name="Since">When it was given to the caller or returned, whichever was last.</param>
public sealed record MySection(
    Guid SectionId, Guid EducationalDiagnosisId, CatalogName Discipline, DiagnosisStudent Student, string State, string? ReturnReason, DateTimeOffset Since);

public sealed record SectionToReassign(
    Guid SectionId, Guid EducationalDiagnosisId, CatalogName Discipline, DiagnosisStudent Student, DiagnosisActor FormerAssignee);

/// <summary>A file opened for reading; the endpoint disposes the stream.</summary>
public sealed record OutsideReportContent(Stream Content, string ContentType, string FileName);

/// <summary>The offered disciplines that have no section yet, the suggested ones first.</summary>
public sealed record ListSectionOptionsQuery(Guid EducationalDiagnosisId) : IQuery<IReadOnlyList<SectionOption>>;

/// <summary>Whom a section can be given to: as the candidates of the care team, with those who are on it.</summary>
public sealed record ListSectionAssigneesQuery(Guid EducationalDiagnosisId, string? Search, string? Sort = null) : IQuery<IReadOnlyList<SectionAssignee>>;

/// <param name="AssigneeId">Null keeps it for the Supervisors.</param>
public sealed record PickSectionCommand(Guid EducationalDiagnosisId, Guid? DisciplineId, Guid? AssigneeId, uint? ExpectedVersion)
    : ICommand<EducationalDiagnosisItem>;

public sealed record GetSectionQuery(Guid Id) : IQuery<SectionDetails>;

/// <param name="AssigneeId">Null keeps it for the Supervisors.</param>
public sealed record AssignSectionCommand(Guid Id, Guid? AssigneeId, uint? ExpectedVersion) : ICommand<SectionDetails>;

public sealed record ToolScoreInput(string? Name, string? Value);

public sealed record ToolResultInput(Guid? ToolId, DateOnly? AppliedOn, IReadOnlyList<ToolScoreInput>? Scores);

/// <param name="Rating">As it was sent: half a point is refused, not rounded.</param>
/// <param name="Answer">Of a yes or no item: <c>Yes</c>, <c>No</c>, or <c>NotAssessed</c> with a note that says why.</param>
public sealed record AnswerInput(Guid? ItemId, decimal? Rating, decimal? Value, string? Answer, string? Note, bool? IsNoteInternal);

/// <summary>Saves the whole form: the texts and the tools replace what is there, and an item that is not among the answers
/// keeps its answer.</summary>
/// <param name="ExpectedVersion">Without it nothing is saved.</param>
public sealed record SaveSectionCommand(
    Guid Id,
    string? Observations,
    string? Strengths,
    string? Needs,
    string? Note,
    bool? IsNoteInternal,
    IReadOnlyList<ToolResultInput>? Tools,
    IReadOnlyList<AnswerInput>? Answers,
    uint? ExpectedVersion) : ICommand<SectionDetails>;

public sealed record ListToolOptionsQuery(Guid Id) : IQuery<IReadOnlyList<CatalogName>>;

public sealed record ListItemOptionsQuery(Guid Id) : IQuery<IReadOnlyList<SectionItemOption>>;

public sealed record AddSectionItemsCommand(Guid Id, IReadOnlyList<Guid>? SkillItemIds, uint? ExpectedVersion) : ICommand<SectionDetails>;

/// <summary>The active checklists of the section's discipline that are not on it.</summary>
public sealed record ListChecklistOptionsQuery(Guid Id) : IQuery<IReadOnlyList<SectionChecklistOption>>;

public sealed record AddSectionChecklistCommand(Guid Id, Guid? ChecklistId, uint? ExpectedVersion) : ICommand<SectionDetails>;

public sealed record RemoveSectionItemCommand(Guid Id, Guid ItemId, uint? ExpectedVersion) : ICommand<SectionDetails>;

/// <param name="Content">Null when no file was sent: the report keeps the one it has.</param>
public sealed record SaveOutsideReportCommand(Guid Id, string? CentreName, string? FileName, byte[]? Content, uint? ExpectedVersion) : ICommand<SectionDetails>
{
    public const int MaxBytes = 10 * 1024 * 1024;
}

/// <summary>A command, because each opening is logged.</summary>
public sealed record OpenOutsideReportCommand(Guid Id) : ICommand<OutsideReportContent>;

/// <summary>Who opened the outside reports the section has had, the newest first. For Supervisors.</summary>
public sealed record ListOutsideReportOpeningsQuery(Guid SectionId) : IQuery<IReadOnlyList<MedicalFileOpeningItem>>;

/// <summary>What is decided for an item: proposed with the signature of its section, or confirmed at the approval.</summary>
/// <param name="Decision"><c>AddToIep</c>, <c>Monitor</c> or <c>NoAction</c>.</param>
/// <param name="Priority">From 1 to 999, as it was sent. Needed for a weak point; at the approval not when nothing is done about
/// it.</param>
public sealed record DecisionInput(Guid? ItemId, string? Decision, decimal? Priority, string? Note, bool? IsNoteInternal);

/// <param name="Proposals">One for each weak point, and one with <c>AddToIep</c> for any strength.</param>
public sealed record SignSectionCommand(Guid Id, IReadOnlyList<DecisionInput>? Proposals, uint? ExpectedVersion) : ICommand<SectionDetails>;

public sealed record ReturnSectionCommand(Guid Id, string? Reason, uint? ExpectedVersion) : ICommand<SectionDetails>;

/// <summary>What the caller has to fill: the returned ones first, then the oldest.</summary>
public sealed record ListMySectionsQuery : IQuery<IReadOnlyList<MySection>>;

/// <summary>The unsigned sections of the caller's students whose assignee is no longer on the care team, for a Supervisor;
/// empty for everyone else.</summary>
public sealed record ListSectionsToReassignQuery : IQuery<IReadOnlyList<SectionToReassign>>;

/// <summary>For the message about a returned section. The event does not carry the reason.</summary>
public interface ISectionReturnReasons
{
    /// <summary>Why each of the sections was last returned; one that never was is absent.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetManyAsync(IReadOnlyCollection<Guid> sectionIds, CancellationToken ct = default);
}
