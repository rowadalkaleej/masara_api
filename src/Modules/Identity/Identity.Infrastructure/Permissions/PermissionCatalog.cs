using System.Text.RegularExpressions;
using BuildingBlocks;
using Identity.Contracts.Access;
using Identity.Domain.Access;
using Identity.Domain.Roles;

namespace Identity.Infrastructure.Permissions;

/// <summary>
/// Every module's permission codes, aggregated once at start-up from the <see cref="IModulePermissions"/>
/// registrations. Fails fast on a duplicate code, a code that is not lowercase dotted, or a code not prefixed
/// by its module, so a typo can never reach a role.
/// </summary>
internal sealed partial class PermissionCatalog
{
    private readonly Dictionary<string, PermissionDefinition> byCode;

    public PermissionCatalog(IEnumerable<IModulePermissions> modules)
    {
        byCode = new Dictionary<string, PermissionDefinition>(StringComparer.Ordinal);
        List<string> problems = [];
        foreach (IModulePermissions module in modules)
        {
            foreach (PermissionDefinition permission in module.Permissions)
            {
                if (!CodePattern().IsMatch(permission.Code))
                {
                    problems.Add($"'{permission.Code}' is not a lowercase dotted code.");
                }
                else if (!string.Equals(permission.Module, ModuleKey(module.Module), StringComparison.Ordinal))
                {
                    problems.Add($"'{permission.Code}' is registered by module '{module.Module}' but not prefixed by it.");
                }

                if (!byCode.TryAdd(permission.Code, permission))
                {
                    problems.Add($"'{permission.Code}' is registered twice.");
                }
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The permission catalog is invalid:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }
    }

    public IReadOnlyCollection<PermissionDefinition> All => byCode.Values;

    public PermissionDefinition? Find(string code) => byCode.GetValueOrDefault(code);

    public bool Contains(string code) => byCode.ContainsKey(code);

    /// <summary>Whether this administrator role, which otherwise holds everything, goes without <paramref name="code"/>.</summary>
    public bool IsWithheldFrom(Role administrator, string code) => byCode.TryGetValue(code, out PermissionDefinition? p) && IsWithheldFrom(administrator, p);

    /// <summary>Whether a caller who holds <paramref name="held"/> may give <paramref name="code"/> to or through a role:
    /// they hold it, it is a marker (<see cref="PermissionDefinition.IsMarker"/>) or staff work that administrators do not do
    /// (<see cref="PermissionDefinition.IsNotForAdministrators"/>), or it is supervisor-only and the role is one of the two
    /// supervisor roles (<see cref="PermissionDefinition.IsSupervisorOnly"/>). One for the Organization Administrator alone goes only with that role, also for
    /// who holds it (<see cref="PermissionDefinition.IsOrganizationAdministratorOnly"/>).</summary>
    /// <param name="to">Null for a role that is being made.</param>
    public bool MayGive(IReadOnlySet<string> held, string code, Role? to)
    {
        PermissionDefinition? p = byCode.GetValueOrDefault(code);
        return p is { IsOrganizationAdministratorOnly: true }
            ? to is { IsOrganizationAdministrator: true }
            : held.Contains(code) || p is not null && (p.IsMarker || p.IsNotForAdministrators || p.IsSupervisorOnly && to is { IsSupervisorRole: true });
    }

    /// <summary>Whether the role has something for the Organization Administrator alone that the caller does not hold: they may appoint somebody else, and not
    /// themselves.</summary>
    public bool WouldGiveThemselves(IReadOnlySet<string> held, Role role) =>
        role.PermissionCodes.Any(c => !held.Contains(c) && byCode.GetValueOrDefault(c) is { IsOrganizationAdministratorOnly: true });

    /// <summary>A role of <paramref name="level"/> may hold a permission whose minimum level is at or below
    /// it: a Branch role only Branch permissions, a Platform role all.</summary>
    public static bool IsAllowedAt(PermissionDefinition permission, ScopeType level) =>
        (int)permission.MinimumLevel <= (int)ToPermissionLevel(level);

    /// <summary>What an administrator role holds: everything allowed at its level that is not withheld from it.</summary>
    public IEnumerable<string> CodesOf(Role administrator) =>
        byCode.Values.Where(p => IsAllowedAt(p, administrator.Level) && !IsWithheldFrom(administrator, p)).Select(p => p.Code);

    private static bool IsWithheldFrom(Role administrator, PermissionDefinition p) =>
        p.IsSupervisorOnly || p.IsNotForAdministrators || p.IsOrganizationAdministratorOnly && !administrator.IsOrganizationAdministrator;

    public static PermissionLevel ToPermissionLevel(ScopeType level) => level switch
    {
        ScopeType.Platform => PermissionLevel.Platform,
        _ => PermissionLevel.Branch,
    };

    public static AccessLevel ToAccessLevel(PermissionLevel level) => level switch
    {
        PermissionLevel.Platform => AccessLevel.Platform,
        _ => AccessLevel.Branch,
    };

    /// <summary>Module registration names are PascalCase (<c>Identity</c>); codes are lowercase.</summary>
    private static string ModuleKey(string module) => module.ToLowerInvariant();

    [GeneratedRegex("^[a-z]+(\\.[a-z_]+)+$")]
    private static partial Regex CodePattern();
}
