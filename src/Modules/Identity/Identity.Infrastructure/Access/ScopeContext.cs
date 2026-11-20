using BuildingBlocks;
using BuildingBlocks.Scope;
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
/// union of the user's active roles at Platform scope, in the company, and in the active branch, resolved per
/// request. Inactive branches are reachable only with <c>organization.branches.manage</c> there (BR-008).
/// Deactivated users get nothing.
/// </summary>
internal sealed class ScopeContext(
    ICurrentUser currentUser,
    IdentityModuleDbContext db,
    IBranchDirectory branches,
    ICompanyDirectory companies,
    IMemoryCache cache) : IScopeContext, IScopeContextInitializer
{
    private static readonly TimeSpan GrantCacheDuration = TimeSpan.FromMinutes(10);

    private UserGrants? grants;
    private Dictionary<Guid, BranchSummary>? companyBranches;

    // Effective sets of this request, by branch (Guid.Empty: company-wide). A request asks several times
    // (endpoint permission, scope decorator, visibility, delegation), and a list over branches asks once
    // per branch, so each set is built once. Read-only once built.
    private readonly Dictionary<Guid, HashSet<string>> effective = [];
    private bool loaded;

    public Guid CompanyId { get; private set; }

    public Guid? ActiveBranchId { get; private set; }

    public bool MustChangePassword { get; private set; }

    public async Task<Result> InitializeAsync(Guid? activeBranchId, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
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

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return grants is null ? new HashSet<string>() : Effective(ActiveBranchId);
    }

    public async Task<bool> CanAccessBranchAsync(Guid branchId, string? permission, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null || !(await BranchesAsync(ct)).TryGetValue(branchId, out BranchSummary? branch))
        {
            return false;
        }

        return Allows(grants, branch, permission);
    }

    public async Task<IReadOnlySet<Guid>> GetAccessibleBranchIdsAsync(string permission, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null)
        {
            return new HashSet<Guid>();
        }

        UserGrants g = grants;
        return (await BranchesAsync(ct)).Values.Where(b => Allows(g, b, permission)).Select(b => b.Id).ToHashSet();
    }

    /// <summary>Every branch of the company the user may work in, with the effective permissions there (for
    /// <c>me/branches</c>).</summary>
    public async Task<IReadOnlyList<(BranchSummary Branch, IReadOnlySet<string> Permissions)>> GetWorkableBranchesAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null)
        {
            return [];
        }

        UserGrants g = grants;
        return [.. (await BranchesAsync(ct)).Values
            .Where(b => Allows(g, b, null))
            .OrderBy(b => b.Code, StringComparer.Ordinal)
            .Select(b => (b, (IReadOnlySet<string>)Effective(b.Id)))];
    }

    /// <summary>The caller's permissions at an exact scope, for delegation checks (BR-014): Platform scope
    /// counts only platform roles; Company adds the company's; a branch adds that branch's, and only if the
    /// caller may work there.</summary>
    public async Task<IReadOnlySet<string>> PermissionsAtAsync(Domain.Access.ScopeType scope, Guid? branchId, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        if (grants is null)
        {
            return new HashSet<string>();
        }

        return scope switch
        {
            Domain.Access.ScopeType.Platform => new HashSet<string>(grants.Platform, StringComparer.Ordinal),
            Domain.Access.ScopeType.Company => Effective(null),
            _ => branchId is { } id && await CanAccessBranchAsync(id, null, ct)
                ? Effective(id)
                : new HashSet<string>(),
        };
    }

    /// <summary>Whether the caller holds <paramref name="permission"/> without needing a branch (platform or
    /// company role), so a list can include every branch's rows and users with no assignment yet.</summary>
    public async Task<bool> HoldsCompanyWideAsync(string permission, CancellationToken ct = default) =>
        (await PermissionsAtAsync(Domain.Access.ScopeType.Company, null, ct)).Contains(permission);

    public async Task<bool> IsBranchActiveAsync(Guid branchId, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return grants is not null && (await BranchesAsync(ct)).TryGetValue(branchId, out BranchSummary? branch) && branch.IsActive;
    }

    private bool Allows(UserGrants g, BranchSummary branch, string? permission)
    {
        if (branch.CompanyId != CompanyId || !g.Covers(CompanyId, branch.Id))
        {
            return false;
        }

        HashSet<string> held = Effective(branch.Id);
        if (!branch.IsActive && !held.Contains(OrganizationPermissions.BranchesManage))
        {
            return false;
        }

        return permission is null || held.Contains(permission);
    }

    private HashSet<string> Effective(Guid? branchId)
    {
        Guid key = branchId ?? Guid.Empty;
        if (!effective.TryGetValue(key, out HashSet<string>? set))
        {
            set = grants!.EffectiveAt(CompanyId, branchId);
            effective[key] = set;
        }

        return set;
    }

    private async Task<Dictionary<Guid, BranchSummary>> BranchesAsync(CancellationToken ct) =>
        companyBranches ??= (await branches.GetAllAsync(CompanyId, ct)).ToDictionary(b => b.Id);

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
        // Release 1 has one company. One small indexed read per request; not cached across requests, so a
        // re-seeded database (tests) never sees a stale id.
        CompanyId = (await companies.GetDefaultAsync(ct))?.Id ?? Guid.Empty;
        grants = await cache.GetOrCreateAsync(
            $"identity:grants:{userId:N}:{user.AccessStamp:N}",
            entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = GrantCacheDuration;
                return LoadGrantsAsync(userId, ct);
            });
    }

    private async Task<UserGrants> LoadGrantsAsync(Guid userId, CancellationToken ct)
    {
        var rows = await (
            from a in db.Assignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where a.UserId == userId && r.IsActive
            from p in db.RolePermissions.AsNoTracking().Where(p => p.RoleId == r.Id).DefaultIfEmpty()
            select new { a.ScopeType, a.ScopeId, Code = (string?)p!.PermissionCode })
            .ToListAsync(ct);

        UserGrants result = new();
        foreach (var row in rows)
        {
            result.Add(row.ScopeType, row.ScopeId, row.Code);
        }

        return result;
    }
}
