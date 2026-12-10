using Education.Domain.Calendar;
using Education.Domain.Structure;
using SharedKernel;

namespace Education.Domain.Operations;

internal enum SubjectRequirement
{
    Mandatory = 0,
    Elective = 1,
}

internal enum FacilityStatus
{
    Active = 0,
    Unavailable = 1,
    Inactive = 2,
}

[Flags]
internal enum AccessibilityFeatures
{
    None = 0,
    WheelchairAccess = 1,
    Elevator = 2,
    AccessibleRestroom = 4,
    SensoryFriendlyLighting = 8,
    SoundInsulation = 16,
    HearingLoop = 32,
    TactileSignage = 64,
    Other = 128,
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

/// <summary>A physical space of a branch (BR-EDU-009). Separate from groups (v2:BR-007).</summary>
internal sealed class Facility : IAuditable
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int LocationMaxLength = 50;
    public const int TextMaxLength = 2000;

    private Facility()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public int Capacity { get; private set; }
    public string? Building { get; private set; }
    public string? Floor { get; private set; }
    public string? Room { get; private set; }
    public AccessibilityFeatures AccessibilityFeatures { get; private set; }
    public string? AccessibilityNotesAr { get; private set; }
    public string? AccessibilityNotesEn { get; private set; }
    public string? EquipmentAr { get; private set; }
    public string? EquipmentEn { get; private set; }
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public FacilityStatus Status { get; private set; }
    public DateOnly? UnavailableFrom { get; private set; }
    public DateOnly? UnavailableUntil { get; private set; }
    public string? UnavailableReasonAr { get; private set; }
    public string? UnavailableReasonEn { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public uint Version { get; private set; }

    internal static Facility Create(Guid branchId, string code, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        Code = code,
        Status = FacilityStatus.Active,
        CreatedAt = now,
        CreatedBy = by,
    };

    internal void Set(FacilityContent c)
    {
        NameAr = c.NameAr.Trim();
        NameEn = c.NameEn.Trim();
        Capacity = c.Capacity;
        Building = Text.Optional(c.Building);
        Floor = Text.Optional(c.Floor);
        Room = Text.Optional(c.Room);
        AccessibilityFeatures = c.AccessibilityFeatures;
        AccessibilityNotesAr = Text.Optional(c.AccessibilityNotesAr);
        AccessibilityNotesEn = Text.Optional(c.AccessibilityNotesEn);
        EquipmentAr = Text.Optional(c.EquipmentAr);
        EquipmentEn = Text.Optional(c.EquipmentEn);
        DescriptionAr = Text.Optional(c.DescriptionAr);
        DescriptionEn = Text.Optional(c.DescriptionEn);
    }

    internal void SetStatus(FacilityStatus status, DateOnly? from, DateOnly? until, string? reasonAr, string? reasonEn)
    {
        Status = status;
        bool unavailable = status == FacilityStatus.Unavailable;
        UnavailableFrom = unavailable ? from : null;
        UnavailableUntil = unavailable ? until : null;
        UnavailableReasonAr = unavailable ? Text.Optional(reasonAr) : null;
        UnavailableReasonEn = unavailable ? Text.Optional(reasonEn) : null;
    }
}

internal sealed record FacilityContent(
    string NameAr,
    string NameEn,
    int Capacity,
    string? Building,
    string? Floor,
    string? Room,
    AccessibilityFeatures AccessibilityFeatures,
    string? AccessibilityNotesAr,
    string? AccessibilityNotesEn,
    string? EquipmentAr,
    string? EquipmentEn,
    string? DescriptionAr,
    string? DescriptionEn);

/// <summary>An educational group of a branch year (BR-EDU-010). Grade, stage and program are optional (v2:BR-008).
/// Its developmental domains are link rows (<c>education.group → catalog.domain</c>), mirrored in
/// <see cref="Domains"/> for the audit trail.</summary>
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
    public Guid? DefaultFacilityId { get; private set; }
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }

    /// <summary>JSON array of the linked domain ids, sorted (audited mirror of the link rows).</summary>
    public string Domains { get; private set; } = "[]";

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

    internal void Set(GroupContent c, string domains)
    {
        NameAr = c.NameAr.Trim();
        NameEn = c.NameEn.Trim();
        ProgramId = c.ProgramId;
        StageId = c.StageId;
        GradeId = c.GradeId;
        AgeMinMonths = c.AgeMinMonths;
        AgeMaxMonths = c.AgeMaxMonths;
        Capacity = c.Capacity;
        DefaultFacilityId = c.DefaultFacilityId;
        DescriptionAr = Text.Optional(c.DescriptionAr);
        DescriptionEn = Text.Optional(c.DescriptionEn);
        Domains = domains;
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
    Guid? DefaultFacilityId,
    string? DescriptionAr,
    string? DescriptionEn);
