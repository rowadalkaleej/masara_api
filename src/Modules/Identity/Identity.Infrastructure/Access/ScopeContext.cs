using BuildingBlocks;
using BuildingBlocks.Scope;
using Configuration.Contracts.Settings;
using Identity.Contracts.Access;
using Identity.Domain;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Organization.Contracts;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Identity.Infrastructure.Access;

/// <summary>
/// The real <see cref="IScopeContext"/> (BR-IAM-005, BR-005, BR-006, BR-015): effective permissions are the
/// union of the user's active roles at Platform scope (the whole organization) and in the active branch, resolved per
/// request. Inactive branches are reachable only with <c>organization.branches.manage</c> there (BR-008).
/// Deactivated users get nothing.
/// </summary>
internal sealed class ScopeContext(
    ICurrentUser currentUser,
    IdentityModuleDbContext db,
    IBranchDirectory branches,
    IGuardianPortal guardianPortal,
    IMemoryCache cache) : IScopeContext, IScopeContextInitializer
{
    private static readonly TimeSpan GrantCacheDuration = TimeSpan.FromMinutes(10);

    private PortalGrants? grants;
    private Dictionary<Guid, BranchSummary>? allBranches;

    // Effective sets of this request, by portal (null: all roles) and branch (Guid.Empty: organization-wide). A
    // request asks several times (endpoint permission, scope decorator, visibility, delegation), and a list over
    // branches asks once per branch, so each set is built once. Read-only once built.
    private readonly Dictionary<(Portal? Portal, Guid Branch), HashSet<string>> effective = [];
    private bool loaded;

    public Guid? ActiveBranchId { get; private set; }

    public bool MustChangePassword { get; private set; }

    public async Task<Result> InitializeAsync(Guid? activeBranchId, bool isOfGuardianPortal, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        IReadOnlyList<Portal> held = grants?.Portals ?? [];
        if ((PortalGrants.IsOnlyAGuardian(held) || isOfGuardianPortal && held.Contains(Portal.Guardian)) && await guardianPortal.IsClosedAsync(ct))
        {
            return IdentityErrors.GuardianPortalClosed;
        }

        if (activeBranchId is { } branchId)
        {
            if (!await CanAccessBranchAsync(branchId, null, ct))
            {
                return IdentityErrors.BranchNotAccessible;
            }

            ActiveBranchId = branchId;
        }

        return Result.Success();
    }

    public Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken ct = default) => GetPermissionsAsync(null, ct);

    /// <summary>The permissions of one portal in the active branch, or of all roles without one (for
    /// <c>me/permissions</c>; access checks never ask by portal).</summary>
    public async Task<IReadOnlySet<string>> GetPermissionsAsync(Portal? portal, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return grants is null ? new HashSet<string>() : Effective(portal, ActiveBranchId);
    }

    /// <summary>The portals the user holds, and the one that answers when <paramref name="requested"/> is asked for. Fails when that is the
    /// Guardian portal and it is closed.</summary>
    public async Task<Result<(Portal? Portal, IReadOnlyList<Portal> Held)>> ResolvePortalAsync(Portal? requested, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        Portal? portal = grants?.Resolve(requested);
        if (portal == Portal.Guardian && await guardianPortal.IsClosedAsync(ct))
        {
            return IdentityErrors.GuardianPortalClosed;
        }

        return (portal, grants?.Portals ?? []);
    }

    public async Task<bool> CanAccessBranchAsync(Guid branchId, string? permission, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null || !(await BranchesAsync(ct)).TryGetValue(branchId, out BranchSummary? branch))
        {
            return false;
        }

        return Allows(null, branch, permission);
    }

    public async Task<IReadOnlySet<Guid>> GetAccessibleBranchIdsAsync(string permission, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null)
        {
            return new HashSet<Guid>();
        }

        return (await BranchesAsync(ct)).Values.Where(b => Allows(null, b, permission)).Select(b => b.Id).ToHashSet();
    }

    /// <summary>Every branch the user may work in, with the effective permissions there, by the roles of one portal or
    /// by all of them without one (for <c>me/branches</c>).</summary>
    public async Task<IReadOnlyList<(BranchSummary Branch, IReadOnlySet<string> Permissions)>> GetWorkableBranchesAsync(
        Portal? portal, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null)
        {
            return [];
        }

        return [.. (await BranchesAsync(ct)).Values
            .Where(b => Allows(portal, b, null))
            .OrderBy(b => b.Code, StringComparer.Ordinal)
            .Select(b => (b, (IReadOnlySet<string>)Effective(portal, b.Id)))];
    }

    /// <summary>The caller's permissions at an exact scope, for delegation checks (BR-014): Platform scope
    /// counts only platform roles; a branch adds that branch's, and only if the caller may work there.</summary>
    public async Task<IReadOnlySet<string>> PermissionsAtAsync(Domain.Access.ScopeType scope, Guid? branchId, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null)
        {
            return new HashSet<string>();
        }

        return scope switch
        {
            Domain.Access.ScopeType.Platform => new HashSet<string>(grants.All.Platform, StringComparer.Ordinal),
            _ => branchId is { } id && await CanAccessBranchAsync(id, null, ct)
                ? Effective(null, id)
                : new HashSet<string>(),
        };
    }

    /// <summary>Whether the caller holds <paramref name="permission"/> without needing a branch (a platform
    /// role), so a list can include every branch's rows and users with no assignment yet.</summary>
    public async Task<bool> HoldsOrganizationWideAsync(string permission, CancellationToken ct = default) =>
        (await PermissionsAtAsync(Domain.Access.ScopeType.Platform, null, ct)).Contains(permission);

    public async Task<bool> IsBranchActiveAsync(Guid branchId, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return grants is not null && (await BranchesAsync(ct)).TryGetValue(branchId, out BranchSummary? branch) && branch.IsActive;
    }

    private bool Allows(Portal? portal, BranchSummary branch, string? permission)
    {
        if (!grants!.Of(portal).Covers(branch.Id))
        {
            return false;
        }

        HashSet<string> held = Effective(portal, branch.Id);
        if (!branch.IsActive && !held.Contains(OrganizationPermissions.BranchesManage))
        {
            return false;
        }

        return permission is null || held.Contains(permission);
    }

    private HashSet<string> Effective(Portal? portal, Guid? branchId)
    {
        (Portal?, Guid) key = (portal, branchId ?? Guid.Empty);
        if (!effective.TryGetValue(key, out HashSet<string>? set))
        {
            set = grants!.Of(portal).EffectiveAt(branchId);
            effective[key] = set;
        }

        return set;
    }

    private async Task<Dictionary<Guid, BranchSummary>> BranchesAsync(CancellationToken ct) =>
        allBranches ??= (await branches.GetAllAsync(ct)).ToDictionary(b => b.Id);

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (loaded)
        {
            return;
        }

        loaded = true;
        if (currentUser.UserId is not { } userId)
        {
            return;
        }

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsActive, u.AccessStamp, u.MustChangePassword })
            .SingleOrDefaultAsync(ct);
        if (user is null || !user.IsActive)
        {
            return;
        }

        MustChangePassword = user.MustChangePassword;
        grants = await cache.GetOrCreateAsync(
            $"identity:grants:{userId:N}:{user.AccessStamp:N}",
            entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = GrantCacheDuration;
                return LoadGrantsAsync(userId, ct);
            });
    }

    private async Task<PortalGrants> LoadGrantsAsync(Guid userId, CancellationToken ct)
    {
        var rows = await (
            from a in db.Assignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where a.UserId == userId && r.IsActive
            from p in db.RolePermissions.AsNoTracking().Where(p => p.RoleId == r.Id).DefaultIfEmpty()
            select new { r.SystemKey, a.ScopeType, a.ScopeId, Code = (string?)p!.PermissionCode })
            .ToListAsync(ct);

        PortalGrants result = new();
        foreach (var row in rows)
        {
            result.Add(row.SystemKey, row.ScopeType, row.ScopeId, row.Code);
        }

        return result;
    }
}
