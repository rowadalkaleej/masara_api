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
public sealed record ListSpecialistsQuery(Guid BranchId, string? Search, int Page = 1, int PageSize = 20)
    : IQuery<PageResponse<SpecialistItem>>, IBranchScoped;

/// <summary>Replaces the professional specializations and leaves the subjects and grades of a specialist who also teaches.</summary>
[RequiresPermission(EducationPermissions.TeachersManage)]
public sealed record SetSpecialistSpecializationsCommand(Guid BranchId, Guid UserId, IReadOnlyList<Guid>? SpecializationIds)
    : ICommand<SpecialistItem>, IBranchScoped;
