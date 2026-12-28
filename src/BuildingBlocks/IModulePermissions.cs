namespace BuildingBlocks;

/// <summary>
/// One module's permission catalog entries. No ASP.NET involved, which is why it lives in
/// <c>BuildingBlocks</c>: Identity aggregates every module's entries into its permission catalog to seed
/// roles and drive the Role Permissions screen. Identity knows the codes, never their meaning.
/// </summary>
public interface IModulePermissions
{
    string Module { get; }
    IReadOnlyList<PermissionDefinition> Permissions { get; }
}

/// <summary>Every module's registration is the same one-liner, so the implementation lives here once.</summary>
public sealed record ModulePermissionsSet(string Module, IReadOnlyList<PermissionDefinition> Permissions) : IModulePermissions;

/// <summary>
/// The lowest level at which a role may hold a permission: one branch, or the whole organization (Platform). A
/// Branch-level role cannot contain a Platform-level permission such as <c>organization.branches.create</c>
/// (BR-IAM-004).
/// </summary>
public enum PermissionLevel
{
    Branch = 0,
    Platform = 2,
}

/// <summary>
/// One permission: a lowercase dotted code (<c>identity.users.view</c>) and its minimum level. The group
/// (<c>users</c>) and the translation key (<c>permissions.identity.users.view</c>) are derived from the code
/// so they cannot drift from it.
/// </summary>
/// <para><see cref="IsMarker"/>: the code says who the holder is in a branch (for example a teacher,
/// <c>education.teaching.assignable</c>) and lets them do nothing by itself. An administrator may give a role that
/// carries a marker without holding the marker, so a branch manager can appoint teachers without being one.</para>
/// <para><see cref="IsSupervisorOnly"/>: only the two special education supervisor roles hold it. The administrator roles,
/// which otherwise hold every permission, do not, yet an administrator may still appoint a supervisor and edit those two
/// roles' permissions.</para>
/// <para><see cref="IsNotForAdministrators"/>: work of the school's staff that the administrator roles do not do. They do not
/// hold it, yet whoever may assign or edit a role may give it, so an administrator still appoints teachers.</para>
/// <para><see cref="IsOrganizationAdministratorOnly"/>: only the Organization Administrator role holds it. No other role can be given it, by whomever. The
/// Platform Administrator does not hold it, and may appoint an Organization Administrator but not themselves.</para>
public sealed record PermissionDefinition(
    string Code, PermissionLevel MinimumLevel, bool IsMarker = false, bool IsSupervisorOnly = false, bool IsNotForAdministrators = false,
    bool IsOrganizationAdministratorOnly = false)
{
    public string Module => Code.Split('.')[0];

    public string Group => Code.Split('.') is { Length: > 2 } parts ? parts[1] : Module;

    public string LabelKey => "permissions." + Code;
}
