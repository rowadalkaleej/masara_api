using Education.Domain.Calendar;
using Education.Domain.Structure;
using SharedKernel;

namespace Education.Domain.Operations;

internal enum SubjectRequirement
{
    Mandatory = 0,
    Elective = 1,
}

internal enum GroupStatus
{
    Planned = 0,
    Active = 1,
    Closed = 2,
}

/// <summary>A subject of a grade, by default or for one program (BR-EDU-006). The stable link that usage counts and
/// teaching assignments reference; <see cref="GradeSubjectPeriod"/> rows say which terms it applies in. <c>IsActive</c> means it has
/// an open period, and <c>Requirement</c> mirrors the open (or last) period.</summary>
internal sealed class GradeSubject : IAuditable
{
    private GradeSubject()
    {
    }

    public Guid Id { get; private set; }
    public Guid GradeId { get; private set; }
    public Guid SubjectId { get; private set; }
    public Guid? ProgramId { get; private set; }
    public SubjectRequirement Requirement { get; private set; }
    public bool IsActive { get; private set; }

    // The subject scale (students plan S15): the same every year.
    public decimal MaxMark { get; private set; } = 100;
    public decimal PassMark { get; private set; } = 60;
    public decimal? CreditHours { get; private set; }
    public decimal? Weight { get; private set; }

    /// <summary>Overrides the programme's and grade's layout (null: inherit).</summary>
    public ResultLayout? ResultLayout { get; private set; }

    public uint Version { get; private set; }

    internal void SetScale(decimal maxMark, decimal passMark, decimal? creditHours, decimal? weight, ResultLayout? layout)
    {
        MaxMark = maxMark;
        PassMark = passMark;
        CreditHours = creditHours;
        Weight = weight;
        ResultLayout = layout;
    }

    internal static GradeSubject Create(Guid gradeId, Guid subjectId, Guid? programId, SubjectRequirement requirement) => new()
    {
        Id = Guid.CreateVersion7(),
        GradeId = gradeId,
        SubjectId = subjectId,
        ProgramId = programId,
        Requirement = requirement,
        IsActive = false,
    };

    /// <summary>Refreshes the summary columns from the link's periods.</summary>
    internal void Sync(IReadOnlyCollection<GradeSubjectPeriod> periods)
    {
        GradeSubjectPeriod? open = periods.FirstOrDefault(p => p.EndTermId is null);
        IsActive = open is not null;
        if (open is not null)
        {
            Requirement = open.Requirement;
        }
    }
}

/// <summary>A part of a grade subject's mark, for one term of the year (students plan S15): for example 30 / 30 / 40
/// for layout A, one component out of 100 for layout B. The components of a subject add up to its maximum mark.</summary>
internal sealed class GradeSubjectComponent : IAuditable
{
    public const int NameMaxLength = 100;
    public const int MaxTerms = 6;

    private GradeSubjectComponent()
    {
    }

    public Guid Id { get; private set; }
    public Guid GradeSubjectId { get; private set; }
    public int TermSequence { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public decimal MaxMark { get; private set; }
    public int Sequence { get; private set; }

    internal static GradeSubjectComponent Create(Guid gradeSubjectId) => new() { Id = Guid.CreateVersion7(), GradeSubjectId = gradeSubjectId };

    internal void Set(int termSequence, string nameAr, string nameEn, decimal maxMark, int sequence)
    {
        TermSequence = termSequence;
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        MaxMark = maxMark;
        Sequence = sequence;
    }
}

/// <summary>When a grade subject applies (lotfi, 2026-12-01): from <c>StartTermId</c> (null: since before terms were
/// tracked) up to, not including, <c>EndTermId</c> (null: still running). Periods of one link never overlap. Terms
/// are the organization's regular terms; their dates decide "on date D" questions.</summary>
internal sealed class GradeSubjectPeriod : IAuditable
{
    private GradeSubjectPeriod()
    {
    }

    public Guid Id { get; private set; }
    public Guid GradeSubjectId { get; private set; }
    public Guid? StartTermId { get; private set; }
    public Guid? EndTermId { get; private set; }
    public SubjectRequirement Requirement { get; private set; }
    public uint Version { get; private set; }

    internal static GradeSubjectPeriod Create(Guid gradeSubjectId, Guid? startTermId, SubjectRequirement requirement) => new()
    {
        Id = Guid.CreateVersion7(),
        GradeSubjectId = gradeSubjectId,
        StartTermId = startTermId,
        Requirement = requirement,
    };

    internal void EndAt(Guid? termId) => EndTermId = termId;
}

/// <summary>An educational group of a branch year (BR-EDU-010). Grade, stage and program are optional (v2:BR-008).
/// The diagnosis categories it serves are link rows (<c>education.group → diagnosis.category</c>, Diagnosis v2 O3),
/// mirrored in <see cref="DiagnosisCategories"/> for the audit trail.</summary>
internal sealed class Group : IAuditable
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;

    private Group()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid AcademicYearId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public Guid? ProgramId { get; private set; }
    public Guid? StageId { get; private set; }
    public Guid? GradeId { get; private set; }
    public int? AgeMinMonths { get; private set; }
    public int? AgeMaxMonths { get; private set; }
    public int Capacity { get; private set; }
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }

    /// <summary>JSON array of the linked diagnosis category ids, sorted (audited mirror of the link rows).</summary>
    public string DiagnosisCategories { get; private set; } = "[]";

    public GroupStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public uint Version { get; private set; }

    internal static Group Create(Guid branchId, Guid yearId, string code, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        AcademicYearId = yearId,
        Code = code,
        Status = GroupStatus.Planned,
        CreatedAt = now,
        CreatedBy = by,
    };

    internal void Set(GroupContent c, string diagnosisCategories)
    {
        NameAr = c.NameAr.Trim();
        NameEn = c.NameEn.Trim();
        ProgramId = c.ProgramId;
        StageId = c.StageId;
        GradeId = c.GradeId;
        AgeMinMonths = c.AgeMinMonths;
        AgeMaxMonths = c.AgeMaxMonths;
        Capacity = c.Capacity;
        DescriptionAr = Text.Optional(c.DescriptionAr);
        DescriptionEn = Text.Optional(c.DescriptionEn);
        DiagnosisCategories = diagnosisCategories;
    }

    internal void SetStatus(GroupStatus status) => Status = status;
}

internal sealed record GroupContent(
    string NameAr,
    string NameEn,
    Guid? ProgramId,
    Guid? StageId,
    Guid? GradeId,
    int? AgeMinMonths,
    int? AgeMaxMonths,
    int Capacity,
    string? DescriptionAr,
    string? DescriptionEn);
