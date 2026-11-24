using SharedKernel;

namespace Education.Domain.Calendar;

internal enum AcademicYearStatus
{
    Planned = 0,
    Active = 1,
    Completed = 2,
    Archived = 3,
}

internal enum TermKind
{
    Regular = 0,
    Supplementary = 1,
}

internal enum TermStatus
{
    Planned = 0,
    Active = 1,
    Completed = 2,
}

internal enum BranchYearStatus
{
    Planned = 0,
    Current = 1,
    Closed = 2,
}

/// <summary>A company academic year (BR-EDU-001, FR-EDU-001). Branches start it to make it their current year.</summary>
internal sealed class AcademicYear : IAuditable
{
    public const int NameMaxLength = 100;

    private AcademicYear()
    {
    }

    public Guid Id { get; private set; }
    public Guid CompanyId { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public AcademicYearStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public uint Version { get; private set; }

    internal static AcademicYear Create(Guid companyId, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        CompanyId = companyId,
        Status = AcademicYearStatus.Planned,
        CreatedAt = now,
        CreatedBy = by,
    };

    internal void Set(string nameAr, string nameEn, string? descriptionAr, string? descriptionEn, DateOnly start, DateOnly end)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        DescriptionAr = Text.Optional(descriptionAr);
        DescriptionEn = Text.Optional(descriptionEn);
        StartDate = start;
        EndDate = end;
    }

    internal void SetStatus(AcademicYearStatus status) => Status = status;
}

/// <summary>A term of a year: a company standard term (<see cref="BranchId"/> null) or a branch's own (D5).</summary>
internal sealed class AcademicTerm : IAuditable
{
    private AcademicTerm()
    {
    }

    public Guid Id { get; private set; }
    public Guid AcademicYearId { get; private set; }
    public Guid? BranchId { get; private set; }
    public TermKind Kind { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public int Sequence { get; private set; }
    public TermStatus Status { get; private set; }
    public uint Version { get; private set; }

    internal static AcademicTerm Create(Guid yearId, Guid? branchId) => new()
    {
        Id = Guid.CreateVersion7(),
        AcademicYearId = yearId,
        BranchId = branchId,
        Status = TermStatus.Planned,
    };

    internal void Set(TermKind kind, string nameAr, string nameEn, DateOnly start, DateOnly end, int sequence, TermStatus status)
    {
        Kind = kind;
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        StartDate = start;
        EndDate = end;
        Sequence = sequence;
        Status = status;
    }
}

/// <summary>A branch's calendar for one company year (FR-EDU-002…004). At most one is <c>Current</c> per branch.</summary>
internal sealed class BranchAcademicYear : IAuditable
{
    private BranchAcademicYear()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid AcademicYearId { get; private set; }
    public BranchYearStatus Status { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public Guid? StartedBy { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public Guid? ClosedBy { get; private set; }
    public uint Version { get; private set; }

    internal static BranchAcademicYear Create(Guid branchId, Guid yearId) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        AcademicYearId = yearId,
        Status = BranchYearStatus.Planned,
    };

    internal void Start(DateTimeOffset now, Guid? by)
    {
        Status = BranchYearStatus.Current;
        StartedAt = now;
        StartedBy = by;
        ClosedAt = null;
        ClosedBy = null;
    }

    internal void Close(DateTimeOffset now, Guid? by)
    {
        Status = BranchYearStatus.Closed;
        ClosedAt = now;
        ClosedBy = by;
    }

    internal void Reopen()
    {
        Status = BranchYearStatus.Current;
        ClosedAt = null;
        ClosedBy = null;
    }
}

internal static class Text
{
    public static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
