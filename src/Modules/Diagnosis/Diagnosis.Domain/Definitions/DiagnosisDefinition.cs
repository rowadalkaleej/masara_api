using SharedKernel;

namespace Diagnosis.Domain.Definitions;

internal enum DiagnosisStatus
{
    Draft,
    Active,
    Inactive,
}

/// <summary>Clinical: a diagnosis made by a clinician. SchoolConcern: a difficulty the school records without a
/// clinical diagnosis (slow learner).</summary>
internal enum DiagnosisNature
{
    Clinical,
    SchoolConcern,
}

internal enum ClassificationSystem
{
    ICD10,
    ICD11,
    DSM5TR,
    Other,
}

/// <summary>
/// A diagnosis (row of <c>diagnosis.diagnoses</c>, Diagnosis v2 step 1). It sits in one category of any level (C2),
/// starts as Draft and becomes Active only through <see cref="Activate"/> by someone with the manage permission (D5,
/// O5). Its code never changes. Its <see cref="Classifications"/> are part of it and are replaced as a set.
/// </summary>
internal sealed class DiagnosisDefinition : IAuditable
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int ShortNameMaxLength = 100;
    public const int AbbreviationMaxLength = 20;
    public const int DescriptionMaxLength = 4000;

    private readonly List<DiagnosisClassification> _classifications = [];

    private DiagnosisDefinition()
    {
    }

    public Guid Id { get; private set; }
    public Guid CategoryId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public string? ShortNameAr { get; private set; }
    public string? ShortNameEn { get; private set; }
    public string? Abbreviation { get; private set; }
    public DiagnosisNature Nature { get; private set; }
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public int Sequence { get; private set; }
    public DiagnosisStatus Status { get; private set; }
    public DateTimeOffset? ActivatedAt { get; private set; }
    public Guid? ActivatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>, the <c>If-Match</c> token.</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<DiagnosisClassification> Classifications => _classifications;

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    public static DiagnosisDefinition Create(Guid? id, string code, Guid categoryId, DiagnosisText text, int sequence, DateTimeOffset now, Guid? by)
    {
        var diagnosis = new DiagnosisDefinition
        {
            Id = id ?? Guid.CreateVersion7(),
            Code = NormalizeCode(code),
            CategoryId = categoryId,
            Sequence = sequence,
            Status = DiagnosisStatus.Draft,
            CreatedAt = now,
            CreatedBy = by,
        };
        diagnosis.SetText(text);
        return diagnosis;
    }

    public void Update(Guid categoryId, int sequence, DiagnosisText text, DateTimeOffset now, Guid? by)
    {
        CategoryId = categoryId;
        Sequence = sequence;
        SetText(text);
        Touch(now, by);
    }

    /// <summary>Replaces the classifications: a row sent with its id keeps its system code (and id); a new row takes
    /// the next code from <paramref name="nextCode"/>; a row left out is removed.</summary>
    public Result SetClassifications(IReadOnlyList<ClassificationInput> inputs, Func<string> nextCode)
    {
        if (inputs.Any(i => i.Id is { } id && _classifications.All(c => c.Id != id)))
        {
            return DiagnosisErrors.ClassificationNotFound;
        }

        if (inputs.GroupBy(i => (i.System, Standard: i.StandardCode.Trim().ToUpperInvariant())).Any(g => g.Count() > 1))
        {
            return DiagnosisErrors.ClassificationDuplicate;
        }

        HashSet<Guid> kept = [.. inputs.Where(i => i.Id is not null).Select(i => i.Id!.Value)];
        _classifications.RemoveAll(c => !kept.Contains(c.Id));
        for (int i = 0; i < inputs.Count; i++)
        {
            ClassificationInput input = inputs[i];
            if (input.Id is { } id)
            {
                _classifications.Single(c => c.Id == id).Set(input, i + 1);
            }
            else
            {
                _classifications.Add(DiagnosisClassification.Create(Id, nextCode(), input, i + 1));
            }
        }

        return Result.Success();
    }

    /// <summary>Draft or Inactive → Active. The category (and its parents) must be active.</summary>
    public Result Activate(bool categoryActive, DateTimeOffset now, Guid? by)
    {
        if (Status == DiagnosisStatus.Active)
        {
            return DiagnosisErrors.DiagnosisStatusMove;
        }

        if (!categoryActive)
        {
            return DiagnosisErrors.DiagnosisCategoryInactive;
        }

        Status = DiagnosisStatus.Active;
        ActivatedAt = now;
        ActivatedBy = by;
        Touch(now, by);
        return Result.Success();
    }

    /// <summary>Active → Inactive.</summary>
    public Result Deactivate(DateTimeOffset now, Guid? by)
    {
        if (Status != DiagnosisStatus.Active)
        {
            return DiagnosisErrors.DiagnosisStatusMove;
        }

        Status = DiagnosisStatus.Inactive;
        Touch(now, by);
        return Result.Success();
    }

    public void SetSequence(int sequence) => Sequence = sequence;

    private void SetText(DiagnosisText t)
    {
        NameAr = t.NameAr.Trim();
        NameEn = t.NameEn.Trim();
        ShortNameAr = Optional(t.ShortNameAr);
        ShortNameEn = Optional(t.ShortNameEn);
        Abbreviation = Optional(t.Abbreviation);
        Nature = t.Nature;
        DescriptionAr = Optional(t.DescriptionAr);
        DescriptionEn = Optional(t.DescriptionEn);
    }

    private void Touch(DateTimeOffset now, Guid? by)
    {
        UpdatedAt = now;
        UpdatedBy = by;
    }

    internal static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The editable text of a diagnosis.</summary>
internal sealed record DiagnosisText(
    string NameAr, string NameEn, string? ShortNameAr, string? ShortNameEn, string? Abbreviation, DiagnosisNature Nature, string? DescriptionAr,
    string? DescriptionEn);

/// <summary>A classification as entered; <see cref="Id"/> set for a row that stays.</summary>
internal sealed record ClassificationInput(
    Guid? Id, ClassificationSystem System, string? SystemOther, string StandardCode, string? Version, string OfficialName, string? ReferenceUrl,
    string? Notes);

/// <summary>A clinical classification of a diagnosis (row of <c>diagnosis.diagnosis_classifications</c>, D2, O6):
/// the standard code of a reference system with its version, official name and link. <see cref="Code"/> is the
/// system's own code (<c>CLS-000001</c>) and never changes.</summary>
internal sealed class DiagnosisClassification
{
    public const int SystemOtherMaxLength = 100;
    public const int StandardCodeMaxLength = 30;
    public const int VersionMaxLength = 30;
    public const int OfficialNameMaxLength = 300;
    public const int ReferenceUrlMaxLength = 500;
    public const int NotesMaxLength = 2000;

    private DiagnosisClassification()
    {
    }

    public Guid Id { get; private set; }
    public Guid DiagnosisId { get; private set; }
    public string Code { get; private set; } = null!;
    public ClassificationSystem System { get; private set; }
    public string? SystemOther { get; private set; }
    public string StandardCode { get; private set; } = null!;
    public string? Version { get; private set; }
    public string OfficialName { get; private set; } = null!;
    public string? ReferenceUrl { get; private set; }
    public string? Notes { get; private set; }
    public int Sequence { get; private set; }

    internal static DiagnosisClassification Create(Guid diagnosisId, string code, ClassificationInput input, int sequence)
    {
        var row = new DiagnosisClassification { Id = Guid.CreateVersion7(), DiagnosisId = diagnosisId, Code = code };
        row.Set(input, sequence);
        return row;
    }

    internal void Set(ClassificationInput input, int sequence)
    {
        System = input.System;
        SystemOther = input.System == ClassificationSystem.Other ? DiagnosisDefinition.Optional(input.SystemOther) : null;
        StandardCode = input.StandardCode.Trim().ToUpperInvariant();
        Version = DiagnosisDefinition.Optional(input.Version);
        OfficialName = input.OfficialName.Trim();
        ReferenceUrl = DiagnosisDefinition.Optional(input.ReferenceUrl);
        Notes = DiagnosisDefinition.Optional(input.Notes);
        Sequence = sequence;
    }
}
