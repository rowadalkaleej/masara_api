using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Diagnosis.Contracts.Metrics;

// Diagnosis plan A3 (R3, R4, R11): the evaluation metrics of a diagnosis and the core metrics every evaluation starts
// with. A metric is a Catalog skill (under a heading = its skill category) scored on a Catalog evaluation scale.
// Discipline is Psychology, SpeechLanguage, OccupationalTherapy, PhysicalTherapy, SpecialEducation, SubjectTeacher
// or Behaviour; Respondent is Staff, Parent or Both.

/// <summary>A metric of a diagnosis (<see cref="DiagnosisId"/> set) or a core metric (null).</summary>
public sealed record MetricItem(
    Guid Id, Guid? DiagnosisId, Guid SkillId, string SkillCode, string NameAr, string NameEn, Guid HeadingId, string HeadingNameAr, string HeadingNameEn,
    Guid? DomainId, string? DomainCode, Guid? ScaleId, string? ScaleCode, string? ScaleNameAr, string? ScaleNameEn, string Discipline, Guid? SubjectId,
    string Respondent, bool Required, decimal? Threshold, bool HigherIsBetter, int Sequence, bool SkillActive);

/// <summary>One metric in a full replacement of a diagnosis's (or the core) metric list. Either <see cref="SkillId"/>
/// (an existing skill of the bank) or <see cref="NewMetric"/> (created in the Catalog under its heading).</summary>
public sealed record MetricInput(
    Guid? SkillId, NewMetricInput? NewMetric, Guid? ScaleId, string Discipline, Guid? SubjectId = null, string Respondent = "Staff",
    bool Required = true, decimal? Threshold = null, bool HigherIsBetter = true);

/// <summary>A new metric: a new Catalog skill under the heading <see cref="HeadingId"/>, or under a new heading
/// (<see cref="NewHeadingNameAr"/>, <see cref="NewHeadingNameEn"/>) of the domain <see cref="DomainId"/>.</summary>
public sealed record NewMetricInput(string NameAr, string NameEn, string? ObservableBehaviorAr = null, string? ObservableBehaviorEn = null,
    Guid? HeadingId = null, Guid? DomainId = null, string? NewHeadingNameAr = null, string? NewHeadingNameEn = null);

public sealed record ListMetricsQuery(Guid? DiagnosisId) : IQuery<IReadOnlyList<MetricItem>>;

[RequiresPermission(DiagnosisPermissions.DefinitionsManage)]
public sealed record SetMetricsCommand(Guid? DiagnosisId, IReadOnlyList<MetricInput> Metrics) : ICommand<IReadOnlyList<MetricItem>>;

/// <summary>A skill of the bank with the diagnoses that already use it.</summary>
public sealed record BankItem(
    Guid SkillId, string Code, string NameAr, string NameEn, Guid HeadingId, string HeadingNameAr, string HeadingNameEn, Guid? DomainId, string? DomainCode,
    IReadOnlyList<Guid> DiagnosisIds, bool InCore);

public sealed record SearchMetricBankQuery(string? Search, Guid? DomainId, int Limit = 50) : IQuery<IReadOnlyList<BankItem>>;

public sealed record ScaleOption(Guid Id, string Code, string NameAr, string NameEn, IReadOnlyList<ScaleLevelItem> Levels);

public sealed record ScaleLevelItem(int Value, string Code, string NameAr, string NameEn, bool MeetsMastery);

public sealed record HeadingOption(Guid Id, string Code, string NameAr, string NameEn, Guid? DomainId);

public sealed record DomainOption(Guid Id, string Code, string NameAr, string NameEn);

/// <summary>What the metric editor offers: scales, domains and headings from the Catalog.</summary>
public sealed record MetricOptions(IReadOnlyList<ScaleOption> Scales, IReadOnlyList<DomainOption> Domains, IReadOnlyList<HeadingOption> Headings);

public sealed record GetMetricOptionsQuery : IQuery<MetricOptions>;
