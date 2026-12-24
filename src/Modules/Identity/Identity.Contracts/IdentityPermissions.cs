using BuildingBlocks;

namespace Identity.Contracts;

/// <summary>
/// The permission codes the Identity module owns, as <c>identity.&lt;resource&gt;.&lt;action&gt;</c> strings.
/// Public so other modules and the role-administration UI can name them; registered with the host in
/// <c>IdentityModule.Register</c> through <c>IModulePermissions</c>.
/// </summary>
public static class IdentityPermissions
{
    public const string Module = "identity";

    public const string UsersView = "identity.users.view";
    public const string UsersCreate = "identity.users.create";
    public const string UsersUpdate = "identity.users.update";
    public const string UsersActivate = "identity.users.activate";
    public const string UsersResetPassword = "identity.users.reset_password";
    public const string RolesView = "identity.roles.view";
    public const string RolesManage = "identity.roles.manage";
    public const string AccessAssign = "identity.access.assign";

    /// <summary>Give and remove the special education Supervisor role, and no other, in any branch (masara_docs
    /// issue 56). It opens the reads that flow needs (staff list, a user's access, roles), not a user's profile.</summary>
    public const string SupervisorsAppoint = "identity.supervisors.appoint";

    public const string SessionsManage = "identity.sessions.manage";
    public const string SecurityEventsView = "identity.security_events.view";

    /// <summary>Edit one's own phones, email and national address (students plan S7: parents).</summary>
    public const string MyContactUpdate = "identity.my_contact.update";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(UsersView, PermissionLevel.Branch),
        new(UsersCreate, PermissionLevel.Branch),
        new(UsersUpdate, PermissionLevel.Branch),
        new(UsersActivate, PermissionLevel.Branch),
        new(UsersResetPassword, PermissionLevel.Branch),
        new(RolesView, PermissionLevel.Branch),
        new(RolesManage, PermissionLevel.Platform),
        new(AccessAssign, PermissionLevel.Branch),
        new(SupervisorsAppoint, PermissionLevel.Platform),
        new(SessionsManage, PermissionLevel.Branch),
        new(SecurityEventsView, PermissionLevel.Branch),
        new(MyContactUpdate, PermissionLevel.Platform),
    ];
}

/// <summary>The cross-module audit trail reader permission (<c>GET /api/v1/audit</c>, history tabs). Served by
/// Identity, which maps the shared audit table.</summary>
public static class AuditPermissions
{
    public const string Module = "Audit";

    public const string View = "audit.view";

    public static IReadOnlyList<PermissionDefinition> All { get; } = [new(View, PermissionLevel.Branch)];
}
