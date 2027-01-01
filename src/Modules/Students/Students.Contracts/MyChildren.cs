using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Students.Contracts.Enrolments;
using Students.Contracts.Families;
using Students.Contracts.Students;

namespace Students.Contracts.MyChildren;

// Students plan ST4: the Parent area. A parent sees only the children they are a guardian of with access, and only
// while the child is an applicant or active (R1); any other student id answers 404.

public sealed record MyChildItem(
    Guid StudentId,
    string FullNameAr,
    string? FullNameEn,
    string StudentNumber,
    Guid BranchId,
    string? BranchNameAr,
    string? BranchNameEn,
    string? GradeNameAr,
    string? GradeNameEn,
    string? GroupNameAr,
    string? GroupNameEn,
    bool HasPhoto,
    string Relation);

[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record ListMyChildrenQuery : IQuery<IReadOnlyList<MyChildItem>>;

/// <summary>A brother or sister who is also the parent's own child.</summary>
public sealed record MyChildSibling(Guid StudentId, string FullNameAr, string? FullNameEn, string Relation);

/// <summary>What a parent sees of a child (S7): Personal, Family and Enrolment (Grades in ST5). Staff-only parts
/// of the file are left empty (review fix): the social research, the Noor record and staff notes.
/// <see cref="Family"/> is the family record (card, address, housing), null when the child has none; the social
/// worker's family-problems flag and the member list (which can name children who are not the parent's) are left out.</summary>
public sealed record MyChildDetails(
    StudentDetails Student,
    IReadOnlyList<GuardianItem> Guardians,
    IReadOnlyList<MyChildSibling> Siblings,
    IReadOnlyList<EnrolmentItem> Enrolments,
    FamilyDetails? Family = null);

[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record GetMyChildQuery(Guid StudentId) : IQuery<MyChildDetails>;

[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record GetMyChildPhotoQuery(Guid StudentId) : IQuery<StudentPhoto>;

/// <summary>Published results only (S16), newest year first.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record GetMyChildResultsQuery(Guid StudentId, Guid? AcademicYearId) : IQuery<IReadOnlyList<Scores.YearResults>>;
