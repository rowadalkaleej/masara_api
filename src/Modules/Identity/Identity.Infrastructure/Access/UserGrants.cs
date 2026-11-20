using Identity.Domain.Access;

namespace Identity.Infrastructure.Access;

/// <summary>
/// Everything one user's active roles grant, by scope: the input to every permission question of a request.
/// Built from one query and cached by <c>(userId, accessStamp)</c>, so any change that bumps the stamp
/// (assignment, role permissions, role or user status, branch status) is seen on the next request.
/// </summary>
internal sealed class UserGrants
{
    private static readonly HashSet<string> None = [];

    public HashSet<string> Platform { get; } = new(StringComparer.Ordinal);
    public Dictionary<Guid, HashSet<string>> Company { get; } = [];
    public Dictionary<Guid, HashSet<string>> Branch { get; } = [];

    /// <summary>Whether the user holds any active role at platform scope, in a company or in a branch (a role
    /// with no permissions still makes the branch the user's).</summary>
    public bool HasPlatformRole { get; private set; }
    public HashSet<Guid> CompaniesWithRole { get; } = [];
    public HashSet<Guid> BranchesWithRole { get; } = [];

    public void Add(ScopeType scopeType, Guid? scopeId, string? code)
    {
        switch (scopeType)
        {
            case ScopeType.Platform:
                HasPlatformRole = true;
                if (code is not null)
                {
                    Platform.Add(code);
                }

                break;
            case ScopeType.Company:
                CompaniesWithRole.Add(scopeId!.Value);
                AddTo(Company, scopeId.Value, code);
                break;
            case ScopeType.Branch:
                BranchesWithRole.Add(scopeId!.Value);
                AddTo(Branch, scopeId.Value, code);
                break;
        }
    }

    /// <summary>Platform ∪ Company(<paramref name="companyId"/>) ∪ Branch(<paramref name="branchId"/>).</summary>
    public HashSet<string> EffectiveAt(Guid companyId, Guid? branchId)
    {
        HashSet<string> result = new(Platform, StringComparer.Ordinal);
        result.UnionWith(Company.GetValueOrDefault(companyId) ?? None);
        if (branchId is { } branch)
        {
            result.UnionWith(Branch.GetValueOrDefault(branch) ?? None);
        }

        return result;
    }

    /// <summary>Whether the user has any role that covers the branch (platform, the branch's company, or the
    /// branch itself).</summary>
    public bool Covers(Guid companyId, Guid branchId) =>
        HasPlatformRole || CompaniesWithRole.Contains(companyId) || BranchesWithRole.Contains(branchId);

    private static void AddTo(Dictionary<Guid, HashSet<string>> map, Guid key, string? code)
    {
        if (!map.TryGetValue(key, out HashSet<string>? set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            map[key] = set;
        }

        if (code is not null)
        {
            set.Add(code);
        }
    }
}
