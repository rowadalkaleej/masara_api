using System.Text.RegularExpressions;
using BuildingBlocks;
using Identity.Contracts.Access;
using Identity.Domain.Access;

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

    /// <summary>Whether the administrator roles, which otherwise hold everything, go without <paramref name="code"/>.</summary>
    public bool IsWithheldFromAdministrators(string code) => byCode.TryGetValue(code, out PermissionDefinition? p) && IsWithheldFromAdministrators(p);

    /// <summary>Whether a caller who holds <paramref name="held"/> may give <paramref name="code"/> to or through a role:
    /// they hold it, it is a marker (<see cref="PermissionDefinition.IsMarker"/>) or staff work that administrators do not do
    /// (<see cref="PermissionDefinition.IsNotForAdministrators"/>), or it is supervisor-only and the role is one of the two
    /// supervisor roles (<see cref="PermissionDefinition.IsSupervisorOnly"/>).</summary>
    public bool MayGive(IReadOnlySet<string> held, string code, bool toSupervisorRole) =>
        held.Contains(code)
        || byCode.TryGetValue(code, out PermissionDefinition? p) && (p.IsMarker || p.IsNotForAdministrators || p.IsSupervisorOnly && toSupervisorRole);

    /// <summary>A role of <paramref name="level"/> may hold a permission whose minimum level is at or below
    /// it: a Branch role only Branch permissions, a Platform role all.</summary>
    public static bool IsAllowedAt(PermissionDefinition permission, ScopeType level) =>
        (int)permission.MinimumLevel <= (int)ToPermissionLevel(level);

    /// <summary>What an administrator role of <paramref name="level"/> holds: everything allowed there that is not
    /// withheld from administrators.</summary>
    public IEnumerable<string> AdministratorCodesAt(ScopeType level) =>
        byCode.Values.Where(p => IsAllowedAt(p, level) && !IsWithheldFromAdministrators(p)).Select(p => p.Code);

    private static bool IsWithheldFromAdministrators(PermissionDefinition p) => p.IsSupervisorOnly || p.IsNotForAdministrators;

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
