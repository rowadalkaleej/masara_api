namespace Education.Contracts;

/// <summary>
/// What later modules ask Education (FR-EDU-072, FR-EDU-004, FR-EDU-094). Grade-subject associations are references
/// only: no module may refuse an individualized goal or skill because its subject or grade is not associated
/// (FR-EDU-051). Year transitions change no developmental data of a student (FR-EDU-005), so there is no reset operation here.
/// </summary>
public interface IEducationDirectory
{
    /// <summary>Whether routine activities may be recorded in the year: it is active or still planned, not completed
    /// (one calendar for every branch).</summary>
    Task<bool> IsYearOpenAsync(Guid academicYearId, CancellationToken ct = default);

    /// <summary>For a command of another module that saves something in the year: from here to the end of the command's
    /// transaction the year and its terms stay as they are. Such commands do not wait for each other, only for changes of the
    /// year. Taken before any other lock; everything that the command decides on is read after this. A query does not call it.
    /// </summary>
    /// <returns>Whether the year is open, as <see cref="IsYearOpenAsync"/> says.</returns>
    Task<bool> KeepYearAsync(Guid academicYearId, CancellationToken ct = default);

    /// <summary>The current academic year of every branch (the one active year), if any.</summary>
    Task<Guid?> GetCurrentYearAsync(CancellationToken ct = default);

    /// <summary>Academic years by id, whatever their status.</summary>
    Task<IReadOnlyList<AcademicYearSummary>> GetYearsAsync(IEnumerable<Guid> academicYearIds, CancellationToken ct = default);

    Task<IReadOnlyList<GroupSummary>> GetGroupsAsync(IEnumerable<Guid> groupIds, CancellationToken ct = default);

    /// <summary>The groups of a branch in a year, by code (the enrolment picker, students plan ST3).</summary>
    Task<IReadOnlyList<GroupSummary>> GetGroupsByBranchAsync(Guid branchId, Guid academicYearId, CancellationToken ct = default);

    /// <summary>The regular terms of a year, by sequence (students plan ST3).</summary>
    Task<IReadOnlyList<TermSummary>> GetTermsAsync(Guid academicYearId, CancellationToken ct = default);

    /// <summary>Terms by id, any year.</summary>
    Task<IReadOnlyList<TermSummary>> GetTermsByIdAsync(IEnumerable<Guid> termIds, CancellationToken ct = default);

    /// <summary>The regular terms that have begun by this day, the first one first, of every year but one that is only planned. The last one is
    /// the current term: it stays so between two terms and after the last one.</summary>
    Task<IReadOnlyList<TermSummary>> GetTermsBegunByAsync(DateOnly day, CancellationToken ct = default);

    /// <summary>Grades by id, active or not, with their names, in the order of the structure: by stage, and within a stage by grade.</summary>
    Task<IReadOnlyList<StructureSummary>> GetGradesAsync(IEnumerable<Guid> gradeIds, CancellationToken ct = default);

    /// <summary>The stage of each of these grades.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> GetStagesOfGradesAsync(IEnumerable<Guid> gradeIds, CancellationToken ct = default);

    /// <summary>Programs by id, active or not, with the grades each one covers, in the order of the structure.</summary>
    Task<IReadOnlyList<ProgramSummary>> GetProgramsAsync(IEnumerable<Guid> programIds, CancellationToken ct = default);

    /// <summary>The subjects a grade has on <paramref name="date"/> (the organization's terms decide when an association
    /// starts and ends), for the defaults (<paramref name="programId"/> null) or one program's variants. For example, a student's
    /// subjects are the subjects of the student's grade on a date.</summary>
    Task<IReadOnlyList<GradeSubjectSummary>> GetGradeSubjectsAsync(Guid gradeId, Guid? programId, DateOnly date, CancellationToken ct = default);

    /// <summary>Every subject period of the given grades (defaults and programme variants), with the dates its start
    /// and end terms begin, so a caller answers "the grade's subjects on date D" for many enrolments and terms with
    /// one query (review fix: replaces one <see cref="GetGradeSubjectsAsync"/> call per enrolment and term).</summary>
    Task<IReadOnlyList<GradeSubjectPeriodSummary>> GetGradeSubjectPeriodsAsync(IEnumerable<Guid> gradeIds, CancellationToken ct = default);

    /// <summary>The scales of grade subjects (students plan S15), with the layout a student of
    /// <paramref name="programId"/> uses (subject, then programme, then grade; G4).</summary>
    Task<IReadOnlyList<Operations.GradeSubjectScale>> GetSubjectScalesAsync(IEnumerable<Guid> gradeSubjectIds, Guid? programId, CancellationToken ct = default);
}

public sealed record GradeSubjectSummary(Guid GradeSubjectId, Guid GradeId, Guid SubjectId, Guid? ProgramId, string Requirement);

/// <summary>A grade subject applies from <see cref="From"/> (null: always) up to, not including, <see cref="Until"/>
/// (null: still running): the start dates of its start and end terms.</summary>
public sealed record GradeSubjectPeriodSummary(Guid GradeSubjectId, Guid GradeId, Guid SubjectId, Guid? ProgramId, string Requirement, DateOnly? From, DateOnly? Until)
{
    public bool AppliesOn(DateOnly date) => (From is not { } from || from <= date) && (Until is not { } until || until > date);

    /// <summary>The defaults (<paramref name="programId"/> null) or one programme's variants of a grade on a date.</summary>
    public static IEnumerable<GradeSubjectPeriodSummary> On(IEnumerable<GradeSubjectPeriodSummary> periods, Guid gradeId, Guid? programId, DateOnly date) =>
        periods.Where(p => p.GradeId == gradeId && p.ProgramId == programId && p.AppliesOn(date));
}

public sealed record GroupSummary(
    Guid Id, Guid BranchId, Guid AcademicYearId, string Code, string NameAr, string NameEn, string Status, int Capacity,
    Guid? GradeId = null, Guid? ProgramId = null);

public sealed record AcademicYearSummary(Guid Id, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, string Status);

/// <summary>A regular term of the organization calendar.</summary>
public sealed record TermSummary(Guid Id, Guid AcademicYearId, int Sequence, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, string Status);

public sealed record StructureSummary(Guid Id, string Code, string NameAr, string NameEn, bool IsActive);

public sealed record ProgramSummary(Guid Id, string Code, string NameAr, string NameEn, bool IsActive, IReadOnlyList<Guid> GradeIds);
