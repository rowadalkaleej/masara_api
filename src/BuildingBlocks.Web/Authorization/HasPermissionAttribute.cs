using Microsoft.AspNetCore.Authorization;

namespace BuildingBlocks.Web.Authorization;

/// <summary>
/// A single-permission route requirement. Module endpoints apply it through
/// <see cref="EndpointAuthorizationExtensions.RequirePermission{TBuilder}"/>; it lives here because a
/// module's <c>*.Infrastructure</c> project cannot reference <c>Api</c>. Multiple instances on the same
/// endpoint combine with AND semantics (every requirement must succeed).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class HasPermissionAttribute(string permission, string? branchRouteKey = null)
    : Attribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public string Permission { get; } = permission;

    /// <summary>For routes that target a branch: the route value holding its id. Holding the permission in that
    /// branch also satisfies the requirement, so a user may act in a branch other than the one they are
    /// working in, provided they hold the permission there.</summary>
    public string? BranchRouteKey { get; } = branchRouteKey;

    public IEnumerable<IAuthorizationRequirement> GetRequirements()
    {
        yield return this;
    }
}
