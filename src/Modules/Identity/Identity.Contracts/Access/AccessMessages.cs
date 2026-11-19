using BuildingBlocks.Messaging;

namespace Identity.Contracts.Access;

/// <summary>Branches the signed-in user may work in, with their role names there (branch switcher, AC-007).</summary>
public sealed record GetMyBranchesQuery : IQuery<IReadOnlyList<MyBranch>>;

public sealed record MyBranch(Guid Id, string Code, string NameAr, string NameEn, bool IsActive, IReadOnlyList<RoleName> Roles);

public sealed record RoleName(Guid Id, string NameAr, string NameEn, string? SystemKey);

/// <summary>Effective permission codes in the request's scope (<c>X-Branch-Id</c>), as UI hints only: the
/// server checks every request itself.</summary>
public sealed record GetMyPermissionsQuery : IQuery<MyPermissions>;

public sealed record MyPermissions(Guid? BranchId, IReadOnlyList<string> Permissions);

/// <summary>A user's assignments grouped Platform / Company / each branch (User Access screen).</summary>
public sealed record GetUserAccessQuery(Guid UserId) : IQuery<UserAccess>;

public sealed record UserAccess(
    Guid UserId,
    IReadOnlyList<AssignmentItem> Platform,
    IReadOnlyList<AssignmentItem> Company,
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
/// permission of the role (BR-014).</summary>
public sealed record AssignRoleCommand(Guid UserId, Guid RoleId, Guid? BranchId) : ICommand<AssignmentItem>;

public sealed record UnassignRoleCommand(Guid UserId, Guid AssignmentId) : ICommand;
