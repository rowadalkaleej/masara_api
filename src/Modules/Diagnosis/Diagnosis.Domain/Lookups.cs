using SharedKernel;

namespace Diagnosis.Domain;

/// <summary>Who assesses a part of an evaluation (revision 2, C1): an editable list seeded with the default
/// disciplines. A discipline that <see cref="NeedsSubject"/> (subject teachers) has one section per Education subject.</summary>
internal sealed class Discipline : IAuditable
{
    private Discipline()
    {
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public bool NeedsSubject { get; private set; }
    public Guid? SpecializationId { get; private set; }
    public int Sequence { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint Version { get; private set; }

    public static Discipline Create(Guid? id, string code, DateTimeOffset now) =>
        new() { Id = id ?? Guid.CreateVersion7(), Code = code.Trim().ToUpperInvariant(), CreatedAt = now, IsActive = true };

    public void Set(string nameAr, string nameEn, bool needsSubject, Guid? specializationId, int sequence)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        NeedsSubject = needsSubject;
        SpecializationId = specializationId;
        Sequence = sequence;
    }

    public void SetActive(bool active) => IsActive = active;
}

/// <summary>A type of evaluation (revision 2, C1): an editable list; <see cref="Purpose"/> is fixed once created.</summary>
internal sealed class EvaluationType : IAuditable
{
    private EvaluationType()
    {
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public EvaluationPurpose Purpose { get; private set; }
    public int Sequence { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint Version { get; private set; }

    public static EvaluationType Create(Guid? id, string code, EvaluationPurpose purpose, DateTimeOffset now) =>
        new() { Id = id ?? Guid.CreateVersion7(), Code = code.Trim().ToUpperInvariant(), Purpose = purpose, CreatedAt = now, IsActive = true };

    public void Set(string nameAr, string nameEn, int sequence)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        Sequence = sequence;
    }

    public void SetActive(bool active) => IsActive = active;
}

/// <summary>One number of the evaluation rating (revision 2, C3: 0 to 10) with what it means.</summary>
internal sealed class RatingLevel
{
    public const int Lowest = 0;
    public const int Highest = 10;

    private RatingLevel()
    {
    }

    public int Value { get; private set; }
    public string MeaningAr { get; private set; } = null!;
    public string MeaningEn { get; private set; } = null!;

    public static RatingLevel Create(int value, string meaningAr, string meaningEn) =>
        new() { Value = value, MeaningAr = meaningAr.Trim(), MeaningEn = meaningEn.Trim() };

    public void Set(string meaningAr, string meaningEn)
    {
        MeaningAr = meaningAr.Trim();
        MeaningEn = meaningEn.Trim();
    }
}

/// <summary>The default weak-point line (Q2): a score below it is a weak point. One row; the supervisor sets it, and
/// can change it on each evaluation before approving.</summary>
internal sealed class RatingSettings
{
    public const int SingletonId = 1;
    public const int DefaultWeakBelow = 7;

    private RatingSettings()
    {
    }

    public int Id { get; private set; }
    public int WeakBelow { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public static RatingSettings Create(int weakBelow, DateTimeOffset now) => new() { Id = SingletonId, WeakBelow = weakBelow, UpdatedAt = now };

    public void Set(int weakBelow, Guid? by, DateTimeOffset now)
    {
        WeakBelow = weakBelow;
        UpdatedBy = by;
        UpdatedAt = now;
    }

    public static bool Valid(int weakBelow) => weakBelow is > RatingLevel.Lowest and <= RatingLevel.Highest;
}

/// <summary>The discipline that assesses a Catalog developmental domain by default (revision 2, C4); a metric can
/// override it.</summary>
internal sealed class DomainDiscipline
{
    private DomainDiscipline()
    {
    }

    public Guid DomainId { get; private set; }
    public Guid DisciplineId { get; private set; }

    public static DomainDiscipline Create(Guid domainId, Guid disciplineId) => new() { DomainId = domainId, DisciplineId = disciplineId };

    public void Set(Guid disciplineId) => DisciplineId = disciplineId;
}
