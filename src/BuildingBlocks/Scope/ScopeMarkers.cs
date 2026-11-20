namespace BuildingBlocks.Scope;

/// <summary>
/// A command or query that targets one branch. <c>ScopeDecorator</c> checks the caller holds the
/// message's <see cref="RequiresPermissionAttribute"/> permission <b>in that branch</b> before the handler
/// runs, and otherwise returns 404, so another branch's data cannot even be probed (BR-006, AC-006).
/// Every message with a <c>Guid BranchId</c> must implement it (checked at start-up and by an
/// architecture test).
/// </summary>
public interface IBranchScoped
{
    Guid BranchId { get; }
}

/// <summary>
/// An operational command that must be rejected (409 <c>organization.branch.inactive</c>) when its
/// branch is inactive (BR-008). Checked by <c>ScopeDecorator</c> once the Organization module provides
/// branch status (<see cref="IScopeContext.IsBranchActiveAsync"/>); administration screens do not use it, so
/// administrators can still edit and reactivate an inactive branch.
/// </summary>
public interface IRequiresActiveBranch : IBranchScoped;

/// <summary>
/// The permission a scoped message is checked against. Usually the same code as the endpoint's
/// <c>.RequirePermission(...)</c>: the route check proves the caller holds it in the active scope, the
/// scope check proves they hold it in the branch the message targets.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RequiresPermissionAttribute(string permission) : Attribute
{
    public string Permission { get; } = permission;
}
