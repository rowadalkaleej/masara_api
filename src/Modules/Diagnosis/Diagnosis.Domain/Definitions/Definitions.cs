using SharedKernel;

namespace Diagnosis.Domain.Definitions;

/// <summary>A diagnosis category (tree, at most three levels, ordered; diagnoses.md §2). Moved from the Catalog with
/// the same ids (A2).</summary>
internal sealed class DiagnosisCategory : IAuditable
{
    public const int MaxDepth = 3;

    private DiagnosisCategory()
    {
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public Guid? ParentId { get; private set; }
    public int Sequence { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint Version { get; private set; }

    public static DiagnosisCategory Create(Guid? id, string code, DateTimeOffset now) =>
        new() { Id = id ?? Guid.CreateVersion7(), Code = code.Trim().ToUpperInvariant(), CreatedAt = now, IsActive = true };

    public void Set(string nameAr, string nameEn, string? descriptionAr, string? descriptionEn, Guid? parentId, int sequence)
    {
        bool changed = NameAr != nameAr.Trim() || NameEn != nameEn.Trim() || DescriptionAr != descriptionAr || DescriptionEn != descriptionEn || ParentId != parentId;
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        DescriptionAr = string.IsNullOrWhiteSpace(descriptionAr) ? null : descriptionAr.Trim();
        DescriptionEn = string.IsNullOrWhiteSpace(descriptionEn) ? null : descriptionEn.Trim();
        ParentId = parentId;
        Sequence = sequence;
        if (changed)
        {
            ReviewedAt = null;
            ReviewedBy = null;
        }
    }

    public void SetSequence(int sequence) => Sequence = sequence;

    public void SetActive(bool active) => IsActive = active;

    public void Review(Guid? by, DateTimeOffset now)
    {
        ReviewedAt = now;
        ReviewedBy = by;
    }
}

/// <summary>A classification code of a diagnosis (DX4): system ICD10, ICD11, DSM5TR or Other.</summary>
internal sealed record DiagnosisCode(string System, string Code, string? SystemOther, string? LabelAr, string? LabelEn);

internal sealed record DiagnosisSubtype(Guid Id, string Code, string NameAr, string NameEn, string? Group, bool Multiple, bool IsActive);

internal sealed record SeverityLevel(Guid Id, string Code, string NameAr, string NameEn, int Value, decimal? Min, decimal? Max);

/// <summary>A severity scale; <see cref="PerSide"/> is Ear or Eye when it is given per side (hearing, vision).</summary>
internal sealed record SeverityScale(Guid Id, string Code, string NameAr, string NameEn, IReadOnlyList<SeverityLevel> Levels, string? PerSide, bool Required, bool IsActive);

internal sealed record ReportFieldOption(Guid Id, string Code, string NameAr, string NameEn, bool IsActive);

internal enum ReportFieldKind
{
    Number,
    Choice,
    MultiChoice,
    Text,
    Date,
    YesNo,
}

/// <summary>A diagnosis-specific field of the report form (R5, e.g. IQ, hearing loss in dB per ear).</summary>
internal sealed record ReportField(
    Guid Id, string Code, string NameAr, string NameEn, ReportFieldKind Kind, string? Unit, decimal? Min, decimal? Max, string? PerSide, bool Required,
    bool IsActive, IReadOnlyList<ReportFieldOption> Options);

/// <summary>
/// A diagnosis the school supports (diagnoses.md §3), with its codes, sub-types, severity scales and report fields
/// kept as JSON on the row (they are always read and written with it). Codes are immutable; a content change clears
/// the review stamp.
/// </summary>
internal sealed class DiagnosisDefinition : IAuditable
{
    private DiagnosisDefinition()
    {
    }

    public Guid Id { get; private set; }
    public Guid CategoryId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public bool IsFormal { get; private set; }
    public bool IsComposite { get; private set; }
    public bool IsActive { get; private set; }
    public int Sequence { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public IReadOnlyList<DiagnosisCode> Codes { get; private set; } = [];
    public IReadOnlyList<DiagnosisSubtype> Subtypes { get; private set; } = [];
    public IReadOnlyList<SeverityScale> Scales { get; private set; } = [];
    public IReadOnlyList<ReportField> Fields { get; private set; } = [];
    public uint Version { get; private set; }

    public static DiagnosisDefinition Create(Guid? id, string code, DateTimeOffset now, bool active = true) =>
        new() { Id = id ?? Guid.CreateVersion7(), Code = code.Trim().ToUpperInvariant(), CreatedAt = now, IsActive = active };

    public void Set(
        Guid categoryId, string nameAr, string nameEn, string? descriptionAr, string? descriptionEn, bool isFormal, bool isComposite,
        IReadOnlyList<DiagnosisCode> codes, IReadOnlyList<DiagnosisSubtype> subtypes, IReadOnlyList<SeverityScale> scales, IReadOnlyList<ReportField> fields)
    {
        CategoryId = categoryId;
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        DescriptionAr = string.IsNullOrWhiteSpace(descriptionAr) ? null : descriptionAr.Trim();
        DescriptionEn = string.IsNullOrWhiteSpace(descriptionEn) ? null : descriptionEn.Trim();
        IsFormal = isFormal;
        IsComposite = isComposite;
        Codes = codes;
        Subtypes = subtypes;
        Scales = scales;
        Fields = fields;
        ReviewedAt = null;
        ReviewedBy = null;
    }

    public void SetActive(bool active) => IsActive = active;

    public void SetSequence(int sequence) => Sequence = sequence;

    public void Review(Guid? by, DateTimeOffset now)
    {
        ReviewedAt = now;
        ReviewedBy = by;
    }

    /// <summary>Every child id (sub-types, scales, levels, fields, options), to check deletions against student use.</summary>
    public IEnumerable<Guid> ChildIds() =>
        Subtypes.Select(s => s.Id)
            .Concat(Scales.SelectMany(s => s.Levels.Select(l => l.Id).Prepend(s.Id)))
            .Concat(Fields.SelectMany(f => f.Options.Select(o => o.Id).Prepend(f.Id)));
}


internal sealed class NoorCategory
{
    private NoorCategory()
    {
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public int Sequence { get; private set; }
    public bool IsActive { get; private set; }

    public static NoorCategory Create(string code, string nameAr, string nameEn, int sequence) =>
        new() { Id = Guid.CreateVersion7(), Code = code, NameAr = nameAr, NameEn = nameEn, Sequence = sequence, IsActive = true };
}

internal sealed class AssessmentInstrument
{
    private AssessmentInstrument()
    {
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public int Sequence { get; private set; }
    public bool IsActive { get; private set; }

    public static AssessmentInstrument Create(string code, string nameAr, string nameEn, int sequence) =>
        new() { Id = Guid.CreateVersion7(), Code = code, NameAr = nameAr, NameEn = nameEn, Sequence = sequence, IsActive = true };
}

/// <summary>
/// A metric of a diagnosis, or a core metric (<see cref="DiagnosisId"/> null, E7): a Catalog skill (R4) scored on a
/// Catalog scale, or numeric against <see cref="Threshold"/>; filled by the <see cref="Discipline"/>'s section.
/// </summary>
internal sealed class DiagnosisMetric : IAuditable
{
    private DiagnosisMetric()
    {
    }

    public Guid Id { get; private set; }
    public Guid? DiagnosisId { get; private set; }
    public Guid SkillId { get; private set; }
    public Guid? ScaleId { get; private set; }
    public Discipline Discipline { get; private set; }
    public Guid? SubjectId { get; private set; }
    public Respondent Respondent { get; private set; }
    public bool Required { get; private set; }
    public decimal? Threshold { get; private set; }
    public bool HigherIsBetter { get; private set; }
    public int Sequence { get; private set; }

    public static DiagnosisMetric Create(Guid? diagnosisId, Guid skillId) =>
        new() { Id = Guid.CreateVersion7(), DiagnosisId = diagnosisId, SkillId = skillId };

    public void Set(Guid? scaleId, Discipline discipline, Guid? subjectId, Respondent respondent, bool required, decimal? threshold, bool higherIsBetter, int sequence)
    {
        ScaleId = scaleId;
        Discipline = discipline;
        SubjectId = discipline == Discipline.SubjectTeacher ? subjectId : null;
        Respondent = respondent;
        Required = required;
        Threshold = scaleId is null ? threshold : null;
        HigherIsBetter = higherIsBetter;
        Sequence = sequence;
    }
}
