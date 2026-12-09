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

    /// <summary>The groups of a branch in a year, by code (the enrolment picker, students plan ST3).</summary>
    Task<IReadOnlyList<GroupSummary>> GetGroupsByBranchAsync(Guid branchId, Guid academicYearId, CancellationToken ct = default);

    /// <summary>The regular terms of a year, by sequence (students plan ST3).</summary>
    Task<IReadOnlyList<TermSummary>> GetTermsAsync(Guid academicYearId, CancellationToken ct = default);

    /// <summary>Terms by id, any year.</summary>
    Task<IReadOnlyList<TermSummary>> GetTermsByIdAsync(IEnumerable<Guid> termIds, CancellationToken ct = default);

    /// <summary>Grades by id, active or not, with their names.</summary>
    Task<IReadOnlyList<StructureSummary>> GetGradesAsync(IEnumerable<Guid> gradeIds, CancellationToken ct = default);

    /// <summary>Programs by id, active or not, with the grades each one covers.</summary>
    Task<IReadOnlyList<ProgramSummary>> GetProgramsAsync(IEnumerable<Guid> programIds, CancellationToken ct = default);

    Task<IReadOnlyList<FacilitySummary>> GetFacilitiesAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>The subjects a grade has on <paramref name="date"/> (the organization's terms decide when an association
    /// starts and ends), for the defaults (<paramref name="programId"/> null) or one program's variants. For example, a student's
    /// subjects are the subjects of the student's grade on a date.</summary>
    Task<IReadOnlyList<GradeSubjectSummary>> GetGradeSubjectsAsync(Guid gradeId, Guid? programId, DateOnly date, CancellationToken ct = default);

    /// <summary>The scales of grade subjects (students plan S15), with the layout a student of
    /// <paramref name="programId"/> uses (subject, then programme, then grade; G4).</summary>
    Task<IReadOnlyList<Operations.GradeSubjectScale>> GetSubjectScalesAsync(IEnumerable<Guid> gradeSubjectIds, Guid? programId, CancellationToken ct = default);
}

public sealed record GradeSubjectSummary(Guid GradeSubjectId, Guid GradeId, Guid SubjectId, Guid? ProgramId, string Requirement);

public sealed record GroupSummary(
    Guid Id, Guid BranchId, Guid AcademicYearId, string Code, string NameAr, string NameEn, string Status, int Capacity,
    Guid? GradeId = null, Guid? ProgramId = null);

/// <summary>A regular term of the organization calendar.</summary>
public sealed record TermSummary(Guid Id, Guid AcademicYearId, int Sequence, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, string Status);

public sealed record StructureSummary(Guid Id, string Code, string NameAr, string NameEn, bool IsActive);

public sealed record ProgramSummary(Guid Id, string Code, string NameAr, string NameEn, bool IsActive, IReadOnlyList<Guid> GradeIds);

public sealed record FacilitySummary(Guid Id, Guid BranchId, string Code, string NameAr, string NameEn, string Status, int Capacity);
