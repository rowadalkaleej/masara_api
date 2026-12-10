using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Diagnosis.Contracts.Definitions;

// Diagnosis plan A2: diagnosis categories and diagnoses in dedicated tables (moved from the Catalog, DX2). Reads need
// any diagnosis permission or catalog.view (checked on the route); writes need diagnosis.definitions.manage.

public sealed record CategoryInput(string Code, string NameAr, string NameEn, string? DescriptionAr = null, string? DescriptionEn = null, Guid? ParentId = null);

public sealed record CategoryItem(
    Guid Id, string Code, string NameAr, string NameEn, string? DescriptionAr, string? DescriptionEn, Guid? ParentId, int Sequence, bool IsActive,
    DateTimeOffset? ReviewedAt, int DiagnosisCount, uint Version);

public sealed record ListCategoriesQuery(bool IncludeInactive = true) : IQuery<IReadOnlyList<CategoryItem>>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record CreateCategoryCommand(CategoryInput Input) : ICommand<CategoryItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record UpdateCategoryCommand(Guid Id, CategoryInput Input, uint? ExpectedVersion) : ICommand<CategoryItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record SetCategoryStatusCommand(Guid Id, bool Active) : ICommand<CategoryItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record DeleteCategoryCommand(Guid Id) : ICommand;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record ReorderCategoriesCommand(Guid? ParentId, IReadOnlyList<Guid> OrderedIds) : ICommand;

/// <summary>A classification code: <c>System</c> is ICD10, ICD11, DSM5TR or Other.</summary>
public sealed record CodeDto(string System, string Code, string? SystemOther = null, string? LabelAr = null, string? LabelEn = null);

/// <summary>A sub-type; sub-types with the same <see cref="Group"/> exclude each other unless <see cref="Multiple"/>.</summary>
public sealed record SubtypeDto(Guid? Id, string Code, string NameAr, string NameEn, string? Group = null, bool Multiple = false, bool IsActive = true);

/// <summary>A band of a severity scale: a hint for the numbers <see cref="From"/> to <see cref="To"/>.</summary>
public sealed record LevelDto(Guid? Id, string Code, string NameAr, string NameEn, int From, int To);

/// <summary>A severity scale of the diagnosis (revision 2, Q3): the severity is a number from <see cref="MinValue"/> to
/// <see cref="MaxValue"/>; <see cref="Levels"/> are optional band hints. <see cref="PerSide"/> is <c>Ear</c>,
/// <c>Eye</c> or null.</summary>
public sealed record SeverityScaleDto(Guid? Id, string Code, string NameAr, string NameEn, int MinValue, int MaxValue, IReadOnlyList<LevelDto>? Levels = null,
    string? PerSide = null, bool Required = false, bool IsActive = true);

public sealed record OptionDto(Guid? Id, string Code, string NameAr, string NameEn, bool IsActive = true);

/// <summary>A report field (R5). <see cref="Kind"/> is Number, Choice, MultiChoice, Text, Date or YesNo.</summary>
public sealed record ReportFieldDto(Guid? Id, string Code, string NameAr, string NameEn, string Kind, string? Unit = null, decimal? Min = null, decimal? Max = null,
    string? PerSide = null, bool Required = false, bool IsActive = true, IReadOnlyList<OptionDto>? Options = null);

public sealed record DiagnosisInput(
    string Code, string NameAr, string NameEn, Guid CategoryId, string? DescriptionAr = null, string? DescriptionEn = null,
    bool IsFormal = true, bool IsComposite = false,
    IReadOnlyList<CodeDto>? Codes = null, IReadOnlyList<SubtypeDto>? Subtypes = null, IReadOnlyList<SeverityScaleDto>? Scales = null,
    IReadOnlyList<ReportFieldDto>? Fields = null);

public sealed record DiagnosisListItem(
    Guid Id, string Code, string NameAr, string NameEn, Guid CategoryId, string CategoryNameAr, string CategoryNameEn, IReadOnlyList<CodeDto> Codes,
    bool IsActive, bool IsFormal, DateTimeOffset? ReviewedAt, int MetricCount);

public sealed record DiagnosisDetails(
    Guid Id, string Code, string NameAr, string NameEn, Guid CategoryId, string CategoryNameAr, string CategoryNameEn, string? DescriptionAr,
    string? DescriptionEn, bool IsFormal, bool IsComposite, bool IsActive, DateTimeOffset? ReviewedAt,
    IReadOnlyList<CodeDto> Codes, IReadOnlyList<SubtypeDto> Subtypes, IReadOnlyList<SeverityScaleDto> Scales, IReadOnlyList<ReportFieldDto> Fields,
    int StudentCount, uint Version);

public sealed record ListDiagnosesQuery(string? Search, Guid? CategoryId, string? Status, string? Review, int Page = 1, int PageSize = 50)
    : IQuery<PageResponse<DiagnosisListItem>>;

public sealed record DiagnosisLookupItem(Guid Id, string Code, string NameAr, string NameEn, Guid CategoryId, string CategoryNameAr, string CategoryNameEn, bool IsActive);

public sealed record LookupDiagnosesQuery(string? Search, bool IncludeInactive = false) : IQuery<IReadOnlyList<DiagnosisLookupItem>>;

public sealed record GetDiagnosisQuery(Guid Id) : IQuery<DiagnosisDetails>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record CreateDiagnosisCommand(DiagnosisInput Input) : ICommand<DiagnosisDetails>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record UpdateDiagnosisCommand(Guid Id, DiagnosisInput Input, uint? ExpectedVersion) : ICommand<DiagnosisDetails>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record SetDiagnosisStatusCommand(Guid Id, bool Active) : ICommand<DiagnosisDetails>;

/// <summary>The review stamp (needs <c>catalog.definitions.review</c>, as every catalogue definition).</summary>
public sealed record ReviewDiagnosisCommand(Guid Id) : ICommand<DiagnosisDetails>;

public sealed record ReviewCategoryCommand(Guid Id) : ICommand<CategoryItem>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record DeleteDiagnosisCommand(Guid Id) : ICommand;

// Reference lists (seeded, read-only in this build).

public sealed record NamedItem(Guid Id, string Code, string NameAr, string NameEn);

public sealed record ListNoorCategoriesQuery : IQuery<IReadOnlyList<NamedItem>>;

public sealed record ListInstrumentsQuery : IQuery<IReadOnlyList<NamedItem>>;
