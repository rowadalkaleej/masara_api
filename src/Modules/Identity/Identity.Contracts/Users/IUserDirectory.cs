using BuildingBlocks.Pagination;

namespace Identity.Contracts.Users;

public sealed record UserSummary(Guid Id, string FullName, string Email, bool IsActive, string? FullNameEn = null, string? EmployeeCode = null);

public sealed record UserRoleName(Guid Id, string NameAr, string NameEn);

/// <summary>A user who holds at least one role in a branch, with those roles.</summary>
public sealed record BranchUser(Guid Id, string FullName, string? FullNameEn, string Email, bool IsActive, IReadOnlyList<UserRoleName> Roles);

/// <summary>Read access to users for other modules (branch manager, users of a branch).</summary>
public interface IUserDirectory
{
    Task<UserSummary?> GetAsync(Guid userId, CancellationToken ct = default);

    Task<IReadOnlyList<UserSummary>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>Users holding any role in the branch, optionally matching one of their names or the email.</summary>
    /// <param name="sort"><c>name</c>, or <c>nameEn</c> for the English name, or the other one of who has none; <c>-</c> before it for descending.
    /// Anything else is <c>name</c>.</param>
    Task<PageResponse<BranchUser>> SearchUsersInBranchAsync(
        Guid branchId, string? search, int page, int pageSize, string? sort = null, CancellationToken ct = default);

    /// <summary>How many active users hold an active role in each branch (branches with none are absent).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountUsersByBranchAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>How many distinct active users hold an active role in any of the branches.</summary>
    Task<int> CountUsersInBranchesAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>The user with this email (case-insensitive), or null.</summary>
    Task<UserSummary?> FindByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>Active users who hold any of <paramref name="permissions"/> through an active role assigned <b>in that
    /// branch</b> (platform roles do not count), each once, ordered by name. Used for capabilities such as
    /// <c>education.teaching.assignable</c>, which mark who a person is in a branch rather than what they may do.</summary>
    /// <param name="sort"><c>nameEn</c> for the order by the English name.</param>
    Task<PageResponse<UserSummary>> SearchBranchHoldersAsync(
        Guid branchId, IReadOnlyCollection<string> permissions, string? search, int page, int pageSize, string? sort = null, CancellationToken ct = default);

    /// <summary>The subset of <paramref name="userIds"/> who are active and hold any of <paramref name="permissions"/>
    /// through an active role assigned in <paramref name="branchId"/>.</summary>
    Task<IReadOnlySet<Guid>> FilterBranchHoldersAsync(
        Guid branchId, IReadOnlyCollection<string> permissions, IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>The staff of a branch: the active users who hold any active role assigned <b>in that branch</b>, each once, ordered
    /// by name. The search and the sort are those of <see cref="SearchBranchHoldersAsync"/>.</summary>
    Task<PageResponse<UserSummary>> SearchStaffOfBranchAsync(
        Guid branchId, string? search, int page, int pageSize, string? sort = null, CancellationToken ct = default);

    /// <summary>The subset of <paramref name="userIds"/> who are staff of the branch, by the same rule.</summary>
    Task<IReadOnlySet<Guid>> FilterStaffOfBranchAsync(Guid branchId, IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>The branches where the user holds <paramref name="permission"/> through a branch-assigned active role.</summary>
    Task<IReadOnlySet<Guid>> GetBranchesHoldingAsync(Guid userId, string permission, CancellationToken ct = default);

    /// <summary>The id of a seeded system role by its key (<c>teacher</c>, <c>branch_manager</c>…), or null.</summary>
    Task<Guid?> GetSystemRoleIdAsync(string systemKey, CancellationToken ct = default);

    /// <summary>Whether the role exists, is active and carries <paramref name="permission"/>.</summary>
    Task<bool> RoleCarriesAsync(Guid roleId, string permission, CancellationToken ct = default);

    /// <summary>Whether the user holds the active Branch Manager role in that branch (the branch manager warning).</summary>
    Task<bool> HoldsBranchManagerRoleAsync(Guid userId, Guid branchId, CancellationToken ct = default);

    /// <summary>Where the active user holds the active special education supervisor roles. To ask about one student,
    /// use the Students module's <c>ISpecialEducationSupervision</c>, which knows the student's branch.</summary>
    Task<SpecialEducationScope> GetSpecialEducationScopeAsync(Guid userId, CancellationToken ct = default);

    /// <summary>The active users who hold the active Special Education Supervisor role in that branch (whom to tell);
    /// the Head Supervisors are not among them.</summary>
    Task<IReadOnlyList<Guid>> GetSupervisorsOfBranchAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>The subset of <paramref name="branchIds"/> that has a Supervisor, by the rule of <see cref="GetSupervisorsOfBranchAsync"/>.</summary>
    Task<IReadOnlySet<Guid>> GetBranchesWithSupervisorAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>The active users who hold the active Head Supervisor role.</summary>
    Task<IReadOnlyList<Guid>> GetHeadSupervisorsAsync(CancellationToken ct = default);

    /// <summary>The active users who hold the active Organization Administrator role (not the Platform Administrator).</summary>
    Task<IReadOnlyList<Guid>> GetOrganizationAdministratorsAsync(CancellationToken ct = default);

    /// <summary>Whether the active user holds the active Organization Administrator or Platform Administrator role.</summary>
    Task<bool> HoldsAdministratorRoleAsync(Guid userId, CancellationToken ct = default);

    /// <summary>The active users who hold the active Branch Manager or Academic Coordinator role in that branch.</summary>
    Task<IReadOnlyList<Guid>> GetManagersAndCoordinatorsOfBranchAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>The active users who hold the active Branch Manager role in that branch.</summary>
    Task<IReadOnlyList<Guid>> GetManagersOfBranchAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>The subset of <paramref name="branchIds"/> that has a Branch Manager, by the rule of <see cref="GetManagersOfBranchAsync"/>.</summary>
    Task<IReadOnlySet<Guid>> GetBranchesWithManagerAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>The ids of the appointments of Supervisors that wait for a Branch Manager, in every branch.</summary>
    Task<IReadOnlyList<Guid>> GetWaitingAppointmentsAsync(CancellationToken ct = default);

    /// <summary>The subset of <paramref name="branchIds"/> where the appointment of a Supervisor waits for a Branch Manager.</summary>
    Task<IReadOnlySet<Guid>> GetBranchesWithWaitingAppointmentAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>The branches where the active user holds the active Branch Manager role.</summary>
    Task<IReadOnlySet<Guid>> GetBranchesManagedByAsync(Guid userId, CancellationToken ct = default);

    /// <summary>The branches where the active user holds the active Academic Coordinator role.</summary>
    Task<IReadOnlySet<Guid>> GetBranchesCoordinatedByAsync(Guid userId, CancellationToken ct = default);

    /// <summary>The active users who hold the active Teacher or Specialist system role in one of the branches, once for each
    /// branch; with <paramref name="userIds"/> only those of them. A custom role does not count, whatever it is called.</summary>
    Task<IReadOnlyList<TeacherOrSpecialist>> GetTeachersAndSpecialistsAsync(
        IEnumerable<Guid> branchIds, IEnumerable<Guid>? userIds = null, CancellationToken ct = default);
}

/// <summary>Someone who holds both roles in the branch is a specialist there.</summary>
public sealed record TeacherOrSpecialist(Guid BranchId, Guid UserId, bool IsSpecialist);

/// <summary>Head Supervisor: every branch. Supervisor: the branches listed.</summary>
public sealed record SpecialEducationScope(bool IsHeadSupervisor, IReadOnlySet<Guid> SupervisorBranchIds);
