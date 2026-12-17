using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Education.Contracts.Teaching;

// Teachers plan T2. A teacher is a user who holds education.teaching.assignable through a role assigned in the
// branch; Education keeps only their subjects, grades, professional specializations and the diagnoses they are
// specialised in (Diagnosis v2 O2), keyed by user id.

/// <summary>A subject, grade, specialization or diagnosis a teacher links to, with its current status.</summary>
public sealed record TeacherRef(Guid Id, string Code, string NameAr, string NameEn, bool IsActive);

public sealed record TeacherItem(
    Guid UserId,
    string FullName,
    string? FullNameEn,
    string Email,
    string? EmployeeCode,
    Guid? PrimarySubjectId,
    IReadOnlyList<TeacherRef> Subjects,
    IReadOnlyList<TeacherRef> Grades,
    int RunningAssignments);

/// <summary>Teachers of the branch: search name, English name, employee code or email; filter by a subject or
/// grade in their specialization, or by a diagnosis they are specialised in (the IEP team list, Diagnosis v2 O2).</summary>
[RequiresPermission(EducationPermissions.TeachersView)]
public sealed record ListTeachersQuery(
    Guid BranchId, string? Search, Guid? SubjectId, Guid? GradeId, int Page = 1, int PageSize = 20, Guid? DiagnosisId = null)
    : IQuery<PageResponse<TeacherItem>>, IBranchScoped;

public sealed record TeacherOption(Guid UserId, string FullName, string? FullNameEn, string? EmployeeCode, bool IsSpecialized);

/// <summary>The teacher picker: teachers of the branch, those whose specialization covers the grade subject (or the
/// grade and subject given) first.</summary>
[RequiresPermission(EducationPermissions.AssignmentsView)]
public sealed record TeacherLookupQuery(Guid BranchId, Guid? GradeSubjectId, Guid? GradeId, Guid? SubjectId, string? Search)
    : IQuery<IReadOnlyList<TeacherOption>>, IBranchScoped;

public sealed record TeacherDetails(
    Guid UserId,
    string FullName,
    string? FullNameEn,
    string Email,
    string? EmployeeCode,
    bool IsActive,
    Guid? PrimarySubjectId,
    IReadOnlyList<TeacherRef> Subjects,
    IReadOnlyList<TeacherRef> Grades,
    IReadOnlyList<TeacherRef> Specializations,
    IReadOnlyList<TeacherRef> Diagnoses,
    IReadOnlyList<Guid> BranchIds,
    string? TemporaryPassword = null)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("UserId = ").Append(UserId).Append(", TemporaryPassword = ").Append(TemporaryPassword is null ? "null" : "***");
        return true;
    }
}

[RequiresPermission(EducationPermissions.TeachersView)]
public sealed record GetTeacherQuery(Guid BranchId, Guid UserId) : IQuery<TeacherDetails>, IBranchScoped;

public sealed record TeacherSpecializationInput(
    IReadOnlyList<Guid>? SubjectIds,
    Guid? PrimarySubjectId,
    IReadOnlyList<Guid>? GradeIds,
    IReadOnlyList<Guid>? SpecializationIds,
    IReadOnlyList<Guid>? DiagnosisIds = null);

/// <summary>The person part of a new teacher: the user account's fields (Identity) and the shared profile fields.</summary>
public sealed record TeacherPersonInput(
    string? FullName,
    string? Email,
    string? PhoneNumber,
    string? PreferredLanguage,
    string? FullNameEn,
    string? Gender,
    string? EmployeeCode,
    string? NationalId,
    string? JobTitle,
    string? Qualification,
    DateOnly? HireDate);

/// <summary>Create a teacher in one step: the user account with the teaching role in this branch and
/// <paramref name="OtherBranchIds"/>, and the specialization. When a user with the email exists and is not a teacher
/// here yet, the role is added to that user instead (nothing is duplicated). Without an invitation a temporary
/// password is returned once.</summary>
[RequiresPermission(EducationPermissions.TeachersManage)]
public sealed record CreateTeacherCommand(
    Guid BranchId,
    TeacherPersonInput Person,
    TeacherSpecializationInput Specialization,
    IReadOnlyList<Guid>? OtherBranchIds,
    Guid? RoleId,
    bool SendInvitation = true) : ICommand<TeacherDetails>, IRequiresActiveBranch;

[RequiresPermission(EducationPermissions.TeachersManage)]
public sealed record SetTeacherSpecializationCommand(Guid BranchId, Guid UserId, TeacherSpecializationInput Input)
    : ICommand<TeacherDetails>, IBranchScoped;
