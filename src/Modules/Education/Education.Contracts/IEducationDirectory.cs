namespace Education.Contracts;

/// <summary>
/// What later modules ask Education (FR-EDU-072, FR-EDU-004, FR-EDU-094). Grade-subject associations are references
/// only: no module may refuse an individualized goal or skill because its subject or grade is not associated
/// (FR-EDU-051). Year transitions change no student data (FR-EDU-005), so there is no reset operation here.
/// </summary>
public interface IEducationDirectory
{
    /// <summary>Whether routine activities may be recorded in the year: it is active or still planned, not completed
    /// (one calendar for every branch).</summary>
    Task<bool> IsYearOpenAsync(Guid academicYearId, CancellationToken ct = default);

    /// <summary>The current academic year of every branch (the one active year), if any.</summary>
    Task<Guid?> GetCurrentYearAsync(CancellationToken ct = default);

    Task<IReadOnlyList<GroupSummary>> GetGroupsAsync(IEnumerable<Guid> groupIds, CancellationToken ct = default);

    Task<IReadOnlyList<FacilitySummary>> GetFacilitiesAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>The subjects a grade has on <paramref name="date"/> (the organization's terms decide when an association
    /// starts and ends), for the defaults (<paramref name="programId"/> null) or one program's variants. For example, a student's
    /// subjects are the subjects of the student's grade on a date.</summary>
    Task<IReadOnlyList<GradeSubjectSummary>> GetGradeSubjectsAsync(Guid gradeId, Guid? programId, DateOnly date, CancellationToken ct = default);
}

public sealed record GradeSubjectSummary(Guid GradeSubjectId, Guid GradeId, Guid SubjectId, Guid? ProgramId, string Requirement);

public sealed record GroupSummary(Guid Id, Guid BranchId, Guid AcademicYearId, string Code, string NameAr, string NameEn, string Status, int Capacity);

public sealed record FacilitySummary(Guid Id, Guid BranchId, string Code, string NameAr, string NameEn, string Status, int Capacity);
