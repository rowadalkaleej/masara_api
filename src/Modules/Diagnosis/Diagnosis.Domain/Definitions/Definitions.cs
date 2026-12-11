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

/// <summary>A classification code of a diagnosis (DX4): system ICD10, ICD11, DSM5TR or Other. Row of
/// <c>diagnosis_codes</c>; the list is replaced as a whole.</summary>
internal sealed class DiagnosisCode : ISequenced
{
    private DiagnosisCode()
    {
    }

    public DiagnosisCode(string system, string code, string? systemOther, string? labelAr, string? labelEn)
    {
        Id = Guid.CreateVersion7();
        System = system;
        Code = code;
        SystemOther = systemOther;
        LabelAr = labelAr;
        LabelEn = labelEn;
    }

    public int Sequence { get; private set; }

    void ISequenced.SetSequence(int sequence) => Sequence = sequence;

    public Guid Id { get; private set; }
    public Guid DiagnosisId { get; private set; }
    public string System { get; private set; } = null!;
    public string Code { get; private set; } = null!;
    public string? SystemOther { get; private set; }
    public string? LabelAr { get; private set; }
    public string? LabelEn { get; private set; }
}

/// <summary>A sub-type of a diagnosis (<c>diagnosis_subtypes</c>). Kept by id: student records point at it.</summary>
internal sealed class DiagnosisSubtype : ISequenced
{
    private DiagnosisSubtype()
    {
    }

    public DiagnosisSubtype(Guid id, string code, string nameAr, string nameEn, string? group, bool multiple, bool isActive)
    {
        Id = id;
        Set(code, nameAr, nameEn, group, multiple, isActive);
    }

    public int Sequence { get; private set; }

    void ISequenced.SetSequence(int sequence) => Sequence = sequence;

    public Guid Id { get; private set; }
    public Guid DiagnosisId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public string? Group { get; private set; }
    public bool Multiple { get; private set; }
    public bool IsActive { get; private set; }

    public void CopyFrom(DiagnosisSubtype o) => Set(o.Code, o.NameAr, o.NameEn, o.Group, o.Multiple, o.IsActive);

    private void Set(string code, string nameAr, string nameEn, string? group, bool multiple, bool isActive)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        Group = group;
        Multiple = multiple;
        IsActive = isActive;
    }
}

/// <summary>A band of a severity scale (<c>diagnosis_severity_levels</c>, Q3): a hint for the numbers
/// <see cref="From"/> to <see cref="To"/> (e.g. 1 = mild).</summary>
internal sealed class SeverityLevel : ISequenced
{
    private SeverityLevel()
    {
    }

    public SeverityLevel(Guid id, string code, string nameAr, string nameEn, int from, int to)
    {
        Id = id;
        Set(code, nameAr, nameEn, from, to);
    }

    public int Sequence { get; private set; }

    void ISequenced.SetSequence(int sequence) => Sequence = sequence;

    public Guid Id { get; private set; }
    public Guid ScaleId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public int From { get; private set; }
    public int To { get; private set; }

    public void CopyFrom(SeverityLevel o) => Set(o.Code, o.NameAr, o.NameEn, o.From, o.To);

    private void Set(string code, string nameAr, string nameEn, int from, int to)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        From = from;
        To = to;
    }
}

/// <summary>A severity scale (<c>diagnosis_severity_scales</c>, Q3): the severity is a number from
/// <see cref="MinValue"/> to <see cref="MaxValue"/>, with optional bands as hints. <see cref="PerSide"/> is Ear or
/// Eye when it is given per side (hearing, vision).</summary>
internal sealed class SeverityScale : ISequenced
{
    private readonly List<SeverityLevel> _levels = [];

    private SeverityScale()
    {
    }

    public SeverityScale(Guid id, string code, string nameAr, string nameEn, int minValue, int maxValue, IEnumerable<SeverityLevel> levels, string? perSide,
        bool required, bool isActive)
    {
        Id = id;
        Set(code, nameAr, nameEn, minValue, maxValue, perSide, required, isActive);
        _levels.AddRange(levels);
        Children.Number(_levels);
    }

    public int Sequence { get; private set; }

    void ISequenced.SetSequence(int sequence) => Sequence = sequence;

    public Guid Id { get; private set; }
    public Guid DiagnosisId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public int MinValue { get; private set; }
    public int MaxValue { get; private set; }
    public string? PerSide { get; private set; }
    public bool Required { get; private set; }
    public bool IsActive { get; private set; }
    public IReadOnlyList<SeverityLevel> Levels => Children.Ordered(_levels);

    /// <summary>The band hint of a value, if any.</summary>
    public SeverityLevel? BandOf(int value) => _levels.FirstOrDefault(l => value >= l.From && value <= l.To);

    public void CopyFrom(SeverityScale o)
    {
        Set(o.Code, o.NameAr, o.NameEn, o.MinValue, o.MaxValue, o.PerSide, o.Required, o.IsActive);
        Children.Sync(_levels, o.Levels, l => l.Id, (a, b) => a.CopyFrom(b));
    }

    private void Set(string code, string nameAr, string nameEn, int minValue, int maxValue, string? perSide, bool required, bool isActive)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        MinValue = minValue;
        MaxValue = maxValue;
        PerSide = perSide;
        Required = required;
        IsActive = isActive;
    }
}

/// <summary>An option of a choice field (<c>diagnosis_report_field_options</c>).</summary>
internal sealed class ReportFieldOption : ISequenced
{
    private ReportFieldOption()
    {
    }

    public ReportFieldOption(Guid id, string code, string nameAr, string nameEn, bool isActive)
    {
        Id = id;
        Set(code, nameAr, nameEn, isActive);
    }

    public int Sequence { get; private set; }

    void ISequenced.SetSequence(int sequence) => Sequence = sequence;

    public Guid Id { get; private set; }
    public Guid FieldId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public bool IsActive { get; private set; }

    public void CopyFrom(ReportFieldOption o) => Set(o.Code, o.NameAr, o.NameEn, o.IsActive);

    private void Set(string code, string nameAr, string nameEn, bool isActive)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        IsActive = isActive;
    }
}

internal enum ReportFieldKind
{
    Number,
    Choice,
    MultiChoice,
    Text,
    Date,
    YesNo,
}

/// <summary>A diagnosis-specific field of the report form (R5, e.g. IQ, hearing loss in dB per ear;
/// <c>diagnosis_report_fields</c>).</summary>
internal sealed class ReportField : ISequenced
{
    private readonly List<ReportFieldOption> _options = [];

    private ReportField()
    {
    }

    public ReportField(
        Guid id, string code, string nameAr, string nameEn, ReportFieldKind kind, string? unit, decimal? min, decimal? max, string? perSide, bool required,
        bool isActive, IEnumerable<ReportFieldOption> options)
    {
        Id = id;
        Set(code, nameAr, nameEn, kind, unit, min, max, perSide, required, isActive);
        _options.AddRange(options);
        Children.Number(_options);
    }

    public int Sequence { get; private set; }

    void ISequenced.SetSequence(int sequence) => Sequence = sequence;

    public Guid Id { get; private set; }
    public Guid DiagnosisId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public ReportFieldKind Kind { get; private set; }
    public string? Unit { get; private set; }
    public decimal? Min { get; private set; }
    public decimal? Max { get; private set; }
    public string? PerSide { get; private set; }
    public bool Required { get; private set; }
    public bool IsActive { get; private set; }
    public IReadOnlyList<ReportFieldOption> Options => Children.Ordered(_options);

    public void CopyFrom(ReportField o)
    {
        Set(o.Code, o.NameAr, o.NameEn, o.Kind, o.Unit, o.Min, o.Max, o.PerSide, o.Required, o.IsActive);
        Children.Sync(_options, o.Options, x => x.Id, (a, b) => a.CopyFrom(b));
    }

    private void Set(string code, string nameAr, string nameEn, ReportFieldKind kind, string? unit, decimal? min, decimal? max, string? perSide, bool required,
        bool isActive)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        Kind = kind;
        Unit = unit;
        Min = min;
        Max = max;
        PerSide = perSide;
        Required = required;
        IsActive = isActive;
    }
}

/// <summary>Keeps child rows by id: updates the ones that stay, adds new ones, removes the rest (their rows are
/// deleted; a row that a student record still uses is refused by its foreign key).</summary>
internal interface ISequenced
{
    int Sequence { get; }

    void SetSequence(int sequence);
}

internal static class Children
{
    public static void Sync<T>(List<T> current, IEnumerable<T> incoming, Func<T, Guid> id, Action<T, T> update) where T : ISequenced
    {
        List<T> wanted = [.. incoming];
        HashSet<Guid> keep = [.. wanted.Select(id)];
        current.RemoveAll(c => !keep.Contains(id(c)));
        foreach (T item in wanted)
        {
            T? existing = current.FirstOrDefault(c => id(c) == id(item));
            if (existing is null)
            {
                current.Add(item);
            }
            else if (!ReferenceEquals(existing, item))
            {
                update(existing, item);
            }
        }

        // The incoming order is kept in the rows' sequence.
        for (int i = 0; i < wanted.Count; i++)
        {
            ((ISequenced)current.First(c => id(c) == id(wanted[i]))!).SetSequence(i + 1);
        }
    }

    public static void Number<T>(List<T> items) where T : ISequenced
    {
        for (int i = 0; i < items.Count; i++)
        {
            items[i].SetSequence(i + 1);
        }
    }

    public static IReadOnlyList<T> Ordered<T>(List<T> items) where T : ISequenced => [.. items.OrderBy(i => i.Sequence)];
}

/// <summary>
/// A diagnosis the school supports (diagnoses.md §3), with its codes, sub-types, severity scales and report fields in
/// child tables (revision 2, C2). Codes are immutable; a content change clears the review stamp.
/// </summary>
internal sealed class DiagnosisDefinition : IAuditable
{
    private readonly List<DiagnosisCode> _codes = [];
    private readonly List<DiagnosisSubtype> _subtypes = [];
    private readonly List<SeverityScale> _scales = [];
    private readonly List<ReportField> _fields = [];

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
    public IReadOnlyList<DiagnosisCode> Codes => Children.Ordered(_codes);
    public IReadOnlyList<DiagnosisSubtype> Subtypes => Children.Ordered(_subtypes);
    public IReadOnlyList<SeverityScale> Scales => Children.Ordered(_scales);
    public IReadOnlyList<ReportField> Fields => Children.Ordered(_fields);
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
        // Codes are plain values: replaced unless unchanged.
        if (!Codes.Select(c => (c.System, c.Code, c.SystemOther, c.LabelAr, c.LabelEn))
                .SequenceEqual(codes.Select(c => (c.System, c.Code, c.SystemOther, c.LabelAr, c.LabelEn))))
        {
            _codes.Clear();
            _codes.AddRange(codes);
            Children.Number(_codes);
        }

        Children.Sync(_subtypes, subtypes, x => x.Id, (a, b) => a.CopyFrom(b));
        Children.Sync(_scales, scales, x => x.Id, (a, b) => a.CopyFrom(b));
        Children.Sync(_fields, fields, x => x.Id, (a, b) => a.CopyFrom(b));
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
            .Concat(Scales.Select(s => s.Id))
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
/// A metric of a diagnosis, or a core metric (<see cref="DiagnosisId"/> null, E7): a Catalog skill (R4) rated 0 to 10
/// (revision 2, C3), or, when <see cref="Unit"/> is set, a quantity measured against the target
/// <see cref="Threshold"/>; filled by the section of its discipline.
/// </summary>
internal sealed class DiagnosisMetric : IAuditable
{
    private DiagnosisMetric()
    {
    }

    public Guid Id { get; private set; }
    public Guid? DiagnosisId { get; private set; }
    public Guid SkillId { get; private set; }
    public string? Unit { get; private set; }
    public Guid DisciplineId { get; private set; }
    public Guid? SubjectId { get; private set; }
    public Respondent Respondent { get; private set; }
    public bool Required { get; private set; }
    public decimal? Threshold { get; private set; }
    public bool HigherIsBetter { get; private set; }
    public int Sequence { get; private set; }

    public static DiagnosisMetric Create(Guid? diagnosisId, Guid skillId) =>
        new() { Id = Guid.CreateVersion7(), DiagnosisId = diagnosisId, SkillId = skillId };

    public const int UnitMaxLength = 30;

    public bool IsQuantity => Unit is not null;

    public void Set(string? unit, Guid disciplineId, bool needsSubject, Guid? subjectId, Respondent respondent, bool required, decimal? threshold,
        bool higherIsBetter, int sequence)
    {
        Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
        DisciplineId = disciplineId;
        SubjectId = needsSubject ? subjectId : null;
        Respondent = respondent;
        Required = required;
        Threshold = Unit is not null ? threshold : null;
        HigherIsBetter = higherIsBetter;
        Sequence = sequence;
    }
}
