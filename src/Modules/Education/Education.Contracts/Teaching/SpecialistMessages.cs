using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Education.Contracts.Teaching;

// A specialist is an active user who holds the active system role Specialist in the branch. Someone who is also a teacher
// there is on both lists, with one set of professional specializations.

public sealed record SpecialistItem(
    Guid UserId, string FullName, string? FullNameEn, string Email, string? EmployeeCode, IReadOnlyList<TeacherRef> Specializations);

/// <summary>Specialists of the branch by name: search name, English name, employee code or email.</summary>
[RequiresPermission(EducationPermissions.TeachersView)]
public sealed record ListSpecialistsQuery(Guid BranchId, string? Search, int Page = 1, int PageSize = 20, string? Sort = null)
    : IQuery<PageResponse<SpecialistItem>>, IBranchScoped;

/// <summary>A teacher or specialist with no Specialization set. Someone with both roles in the branch is a specialist there.</summary>
public sealed record StaffWithoutSpecialization(Guid UserId, string FullName, string? FullNameEn, string? EmployeeCode, bool IsSpecialist);

/// <summary>The active users with the system role Teacher or Specialist in the branch who have no Specialization set, by name, each
/// once. Subjects and grades are no Specialization.</summary>
[RequiresPermission(EducationPermissions.TeachersView)]
public sealed record ListStaffWithoutSpecializationQuery(Guid BranchId) : IQuery<IReadOnlyList<StaffWithoutSpecialization>>, IBranchScoped;

/// <summary>Replaces the professional specializations and leaves the subjects and grades of a specialist who also teaches.</summary>
[RequiresPermission(EducationPermissions.TeachersManage)]
public sealed record SetSpecialistSpecializationsCommand(Guid BranchId, Guid UserId, IReadOnlyList<Guid>? SpecializationIds)
    : ICommand<SpecialistItem>, IBranchScoped;
