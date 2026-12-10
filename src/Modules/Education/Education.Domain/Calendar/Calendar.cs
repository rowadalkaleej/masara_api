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

/// <summary>An academic year of the organization (BR-EDU-001, FR-EDU-001), one calendar for every branch. At most
/// one year is <c>Active</c>: the current year of every branch.</summary>
internal sealed class AcademicYear : IAuditable
{
    public const int NameMaxLength = 100;

    private AcademicYear()
    {
    }

    public Guid Id { get; private set; }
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

    internal static AcademicYear Create(DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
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

/// <summary>A term of a year. Every term belongs to the whole organization (one calendar for all branches).</summary>
internal sealed class AcademicTerm : IAuditable
{
    private AcademicTerm()
    {
    }

    public Guid Id { get; private set; }
    public Guid AcademicYearId { get; private set; }
    public TermKind Kind { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public int Sequence { get; private set; }
    public TermStatus Status { get; private set; }
    public uint Version { get; private set; }

    internal static AcademicTerm Create(Guid yearId) => new()
    {
        Id = Guid.CreateVersion7(),
        AcademicYearId = yearId,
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

internal static class Text
{
    public static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
