using Education.Domain.Calendar;
using SharedKernel;

namespace Education.Domain.Operations;

internal enum SubjectRequirement
{
    Mandatory = 0,
    Elective = 1,
}

internal enum OfferingKind
{
    Stage = 0,
    Grade = 1,
    Subject = 2,
    Program = 3,
    GradeSubject = 4,
}

/// <summary>A branch's selection of a company definition (FR-SEL-02). Never deleted.</summary>
internal enum SelectionStatus
{
    Available = 0,
    TemporarilyUnavailable = 1,
    Discontinued = 2,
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

/// <summary>A subject of a grade, by default or for one program (BR-EDU-006). The stable link that offerings and usage
/// counts reference; <see cref="GradeSubjectPeriod"/> rows say which terms it applies in. <c>IsActive</c> means it has
/// an open period, and <c>Requirement</c> mirrors the open (or last) period.</summary>
internal sealed class GradeSubject : IAuditable
{
    private GradeSubject()
    {
    }

    public Guid Id { get; private set; }
    public Guid CompanyId { get; private set; }
    public Guid GradeId { get; private set; }
    public Guid SubjectId { get; private set; }
    public Guid? ProgramId { get; private set; }
    public SubjectRequirement Requirement { get; private set; }
    public bool IsActive { get; private set; }
    public uint Version { get; private set; }

    internal static GradeSubject Create(Guid companyId, Guid gradeId, Guid subjectId, Guid? programId, SubjectRequirement requirement) => new()
    {
        Id = Guid.CreateVersion7(),
        CompanyId = companyId,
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

/// <summary>When a grade subject applies (lotfi, 2026-12-01): from <c>StartTermId</c> (null: since before terms were
/// tracked) up to, not including, <c>EndTermId</c> (null: still running). Periods of one link never overlap. Terms
/// are company regular terms; their dates decide "on date D" questions.</summary>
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

/// <summary>A branch's educational offering (BR-EDU-008): a stage, grade, subject, grade subject or program it
/// provides, for every year or one year.</summary>
internal sealed class BranchOffering : IAuditable
{
    private BranchOffering()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public OfferingKind Kind { get; private set; }

    // Exactly one of the five is set, the one matching Kind (check ck_branch_offerings_target); each has a foreign key.
    public Guid? StageId { get; private set; }
    public Guid? GradeId { get; private set; }
    public Guid? SubjectId { get; private set; }
    public Guid? ProgramId { get; private set; }
    public Guid? GradeSubjectId { get; private set; }

    /// <summary>The offered row, whatever its kind: a stored generated column (<c>coalesce</c> of the five above).</summary>
    public Guid DefinitionId { get; private set; }
    public Guid? AcademicYearId { get; private set; }
    public SelectionStatus Status { get; private set; }
    public DateOnly? UnavailableUntil { get; private set; }
    public string? NoteAr { get; private set; }
    public string? NoteEn { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public uint Version { get; private set; }

    internal static BranchOffering Create(Guid branchId, OfferingKind kind, Guid definitionId, Guid? yearId) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        Kind = kind,
        StageId = kind == OfferingKind.Stage ? definitionId : null,
        GradeId = kind == OfferingKind.Grade ? definitionId : null,
        SubjectId = kind == OfferingKind.Subject ? definitionId : null,
        ProgramId = kind == OfferingKind.Program ? definitionId : null,
        GradeSubjectId = kind == OfferingKind.GradeSubject ? definitionId : null,
        DefinitionId = definitionId,
        AcademicYearId = yearId,
    };

    internal void Set(SelectionStatus status, DateOnly? until, string? noteAr, string? noteEn, DateTimeOffset now, Guid? by)
    {
        Status = status;
        UnavailableUntil = status == SelectionStatus.TemporarilyUnavailable ? until : null;
        NoteAr = Text.Optional(noteAr);
        NoteEn = Text.Optional(noteEn);
        UpdatedAt = now;
        UpdatedBy = by;
    }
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
    public Guid CompanyId { get; private set; }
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

    internal static Facility Create(Guid companyId, Guid branchId, string code, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        CompanyId = companyId,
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
    public Guid CompanyId { get; private set; }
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

    internal static Group Create(Guid companyId, Guid branchId, Guid yearId, string code, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        CompanyId = companyId,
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
