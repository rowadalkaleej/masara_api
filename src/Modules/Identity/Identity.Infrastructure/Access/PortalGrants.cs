using Identity.Contracts.Access;
using Identity.Contracts.Parents;
using Identity.Domain.Access;

namespace Identity.Infrastructure.Access;

/// <summary>
/// One user's grants, all together and by portal. Every access check uses <see cref="All"/>; the portals only decide
/// what <c>me/branches</c> and <c>me/permissions</c> answer. Which portal a role belongs to is decided here only.
/// </summary>
internal sealed class PortalGrants
{
    private readonly UserGrants staff = new();
    private readonly UserGrants guardian = new();

    public UserGrants All { get; } = new();

    /// <summary>The portals held through an active role, whatever the status of its branch.</summary>
    public IReadOnlyList<Portal> Portals =>
        [.. new[] { Portal.Staff, Portal.Guardian }.Where(p => Of(p).HasAnyRole)];

    public static Portal PortalOf(string? roleSystemKey) =>
        roleSystemKey == ParentRole.SystemKey ? Portal.Guardian : Portal.Staff;

    /// <summary>By the portals of someone's active roles. The one meaning of it, also for <see cref="OnlyGuardians"/>.</summary>
    public static bool IsOnlyAGuardian(IEnumerable<Portal> ofActiveRoles) => ofActiveRoles.Distinct().ToArray() is [Portal.Guardian];

    public void Add(string? roleSystemKey, ScopeType scopeType, Guid? scopeId, string? code)
    {
        All.Add(scopeType, scopeId, code);
        Of(PortalOf(roleSystemKey)).Add(scopeType, scopeId, code);
    }

    /// <summary>The grants of one portal, or all of them without one.</summary>
    public UserGrants Of(Portal? portal) => portal switch
    {
        Portal.Staff => staff,
        Portal.Guardian => guardian,
        _ => All,
    };

    /// <summary>The requested portal if held, else the one held. Null when none is requested or held.</summary>
    public Portal? Resolve(Portal? requested)
    {
        if (requested is not { } portal)
        {
            return null;
        }

        IReadOnlyList<Portal> held = Portals;
        return held.Contains(portal) ? portal : held.Count > 0 ? held[0] : null;
    }
}
