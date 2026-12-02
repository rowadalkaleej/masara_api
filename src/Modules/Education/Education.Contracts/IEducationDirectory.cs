namespace Education.Contracts;

/// <summary>
/// What later modules ask Education (FR-EDU-072, FR-EDU-004, FR-EDU-094). Grade-subject associations are references
/// only: no module may refuse an individualized goal or skill because its subject or grade is not associated
/// (FR-EDU-051). Year transitions change no student data (FR-EDU-005), so there is no reset operation here.
/// </summary>
public interface IEducationDirectory
{
    /// <summary>Whether the branch offers the definition (available or temporarily unavailable), for every year or
    /// for <paramref name="academicYearId"/>.</summary>
    Task<bool> IsOfferedAsync(Guid branchId, string kind, Guid definitionId, Guid? academicYearId, CancellationToken ct = default);

    /// <summary>Whether routine activities may be recorded in the branch's year: the year is the branch's current
    /// one or still planned, not closed.</summary>
    Task<bool> IsYearOpenAsync(Guid branchId, Guid academicYearId, CancellationToken ct = default);

    /// <summary>The branch's current academic year, if any.</summary>
    Task<Guid?> GetCurrentYearAsync(Guid branchId, CancellationToken ct = default);

    Task<IReadOnlyList<GroupSummary>> GetGroupsAsync(IEnumerable<Guid> groupIds, CancellationToken ct = default);

    Task<IReadOnlyList<FacilitySummary>> GetFacilitiesAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>The subjects a grade has on <paramref name="date"/> (company terms decide when an association starts and
    /// ends), for the defaults (<paramref name="programId"/> null) or one program's variants. For example, a student's
    /// subjects are the subjects of the student's grade on a date.</summary>
    Task<IReadOnlyList<GradeSubjectSummary>> GetGradeSubjectsAsync(Guid gradeId, Guid? programId, DateOnly date, CancellationToken ct = default);
}

public sealed record GradeSubjectSummary(Guid GradeSubjectId, Guid GradeId, Guid SubjectId, Guid? ProgramId, string Requirement);

public sealed record GroupSummary(Guid Id, Guid BranchId, Guid AcademicYearId, string Code, string NameAr, string NameEn, bool IsPrimaryType, string Status, int Capacity);

public sealed record FacilitySummary(Guid Id, Guid BranchId, string Code, string NameAr, string NameEn, string Status, int Capacity);
