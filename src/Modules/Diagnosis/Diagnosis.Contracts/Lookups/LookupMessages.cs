using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Diagnosis.Contracts.Lookups;

// Diagnosis revision 2: editable disciplines and evaluation types (C1), the 0–10 rating with the default weak-point
// line (C3, Q1, Q2), and the default discipline of each Catalog developmental domain (C4). Reads need any Diagnosis
// permission or catalog.view; writes need diagnosis.definitions.manage, except the weak-point line, which the
// supervisor (diagnosis.evaluations.approve) sets.

public sealed record DisciplineItem(
    Guid Id, string Code, string NameAr, string NameEn, bool NeedsSubject, Guid? SpecializationId, int Sequence, bool IsActive, bool InUse, uint Version);

public sealed record DisciplineInput(string Code, string NameAr, string NameEn, bool NeedsSubject = false, Guid? SpecializationId = null);

public sealed record ListDisciplinesQuery(bool IncludeInactive = true) : IQuery<IReadOnlyList<DisciplineItem>>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record CreateDisciplineCommand(DisciplineInput Input) : ICommand<DisciplineItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record UpdateDisciplineCommand(Guid Id, DisciplineInput Input, uint? ExpectedVersion) : ICommand<DisciplineItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record SetDisciplineStatusCommand(Guid Id, bool Active) : ICommand<DisciplineItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record DeleteDisciplineCommand(Guid Id) : ICommand;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record ReorderDisciplinesCommand(IReadOnlyList<Guid> OrderedIds) : ICommand;

/// <summary>An evaluation type. <see cref="Purpose"/> is Initial, Review or Other and cannot change once created.</summary>
public sealed record EvaluationTypeItem(Guid Id, string Code, string NameAr, string NameEn, string Purpose, int Sequence, bool IsActive, bool InUse, uint Version);

public sealed record EvaluationTypeInput(string Code, string NameAr, string NameEn, string Purpose = "Other");

public sealed record ListEvaluationTypesQuery(bool IncludeInactive = true) : IQuery<IReadOnlyList<EvaluationTypeItem>>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record CreateEvaluationTypeCommand(EvaluationTypeInput Input) : ICommand<EvaluationTypeItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record UpdateEvaluationTypeCommand(Guid Id, EvaluationTypeInput Input, uint? ExpectedVersion) : ICommand<EvaluationTypeItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record SetEvaluationTypeStatusCommand(Guid Id, bool Active) : ICommand<EvaluationTypeItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record DeleteEvaluationTypeCommand(Guid Id) : ICommand;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record ReorderEvaluationTypesCommand(IReadOnlyList<Guid> OrderedIds) : ICommand;

/// <summary>A number of the 0–10 rating and what it means.</summary>
public sealed record RatingLevelItem(int Value, string MeaningAr, string MeaningEn);

/// <summary>The rating and the default weak-point line: a score below <see cref="WeakBelow"/> is a weak point.</summary>
/// <summary>The 0–10 meanings and the default weak-point line. <paramref name="CanSetDefault"/>: the caller may change the
/// default line (school-wide approve rights; decided 2026-12-11).</summary>
public sealed record Rating(IReadOnlyList<RatingLevelItem> Levels, int WeakBelow, bool CanSetDefault = false);

public sealed record GetRatingQuery : IQuery<Rating>;

/// <summary>Sets the meaning of every number 0–10.</summary>
public sealed record SetRatingLevelsCommand(IReadOnlyList<RatingLevelItem> Levels) : ICommand<Rating>;

/// <summary>Sets the default weak-point line (1–10) of new evaluations.</summary>
public sealed record SetWeakBelowCommand(int WeakBelow) : ICommand<Rating>;

/// <summary>A Catalog developmental domain and the discipline that assesses it by default.</summary>
public sealed record DomainDisciplineItem(Guid DomainId, string DomainCode, string DomainNameAr, string DomainNameEn, Guid? DisciplineId);

public sealed record ListDomainDisciplinesQuery : IQuery<IReadOnlyList<DomainDisciplineItem>>;

public sealed record DomainDisciplineInput(Guid DomainId, Guid? DisciplineId);

public sealed record SetDomainDisciplinesCommand(IReadOnlyList<DomainDisciplineInput> Items) : ICommand<IReadOnlyList<DomainDisciplineItem>>;
