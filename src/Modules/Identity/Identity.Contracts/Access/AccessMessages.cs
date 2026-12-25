using BuildingBlocks.Messaging;

namespace Identity.Contracts.Access;

/// <summary>Branches the signed-in user may work in, with their role names there (branch switcher, AC-007). A user whose
/// only active role is Parent gets just the branches of the children they have access to, possibly none.</summary>
public sealed record GetMyBranchesQuery(Portal? Portal = null) : IQuery<IReadOnlyList<MyBranch>>;

public sealed record MyBranch(Guid Id, string Code, string NameAr, string NameEn, bool IsActive, IReadOnlyList<RoleName> Roles);

public sealed record RoleName(Guid Id, string NameAr, string NameEn, string? SystemKey);

/// <summary>Effective permission codes in the request's scope (<c>X-Branch-Id</c>), as UI hints only: the
/// server checks every request itself.</summary>
public sealed record GetMyPermissionsQuery(Portal? Portal = null) : IQuery<MyPermissions>;

/// <summary><see cref="IsGuardian"/>: the user holds the active Parent role, whatever else they hold. The permissions do
/// not tell, because administrators hold those of a guardian too.</summary>
public sealed record MyPermissions(
    Guid? BranchId, IReadOnlyList<string> Permissions, bool IsGuardian, Portal? Portal, IReadOnlyList<Portal> Portals);

/// <summary>Where the signed-in user acts as special education supervisor: everywhere (Head Supervisor), or in the
/// branches where they are a Supervisor, ordered by code and active or not.</summary>
public sealed record GetMySpecialEducationScopeQuery : IQuery<MySpecialEducationScope>;

public sealed record MySpecialEducationScope(bool IsHeadSupervisor, IReadOnlyList<SupervisorBranch> SupervisorBranches);

public sealed record SupervisorBranch(Guid Id, string Code, string NameAr, string NameEn, bool IsActive);

/// <summary>A user's assignments grouped Platform (whole organization) / each branch (User Access screen).</summary>
public sealed record GetUserAccessQuery(Guid UserId) : IQuery<UserAccess>;

public sealed record UserAccess(
    Guid UserId,
    IReadOnlyList<AssignmentItem> Platform,
    IReadOnlyList<BranchAccess> Branches);

public sealed record BranchAccess(Guid BranchId, string Code, string NameAr, string NameEn, bool IsActive, IReadOnlyList<AssignmentItem> Assignments);

public sealed record AssignmentItem(
    Guid Id,
    Guid RoleId,
    string RoleNameAr,
    string RoleNameEn,
    string? RoleSystemKey,
    bool RoleIsActive,
    AccessLevel Scope,
    Guid? ScopeId,
    DateTimeOffset AssignedAt);

/// <summary>Give <see cref="UserId"/> a role at a scope (BR-IAM-005). <see cref="BranchId"/> is required for a
/// branch-level role and ignored otherwise. The caller must hold <c>identity.access.assign</c> there and every
/// permission of the role (BR-014); for the special education Supervisor role <c>identity.supervisors.appoint</c>
/// replaces the first.</summary>
public sealed record AssignRoleCommand(Guid UserId, Guid RoleId, Guid? BranchId) : ICommand<AssignmentItem>;

public sealed record UnassignRoleCommand(Guid UserId, Guid AssignmentId) : ICommand;
