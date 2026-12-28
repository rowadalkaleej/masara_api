namespace Identity.Contracts.Access;

/// <summary>A role's level, or the scope of an assignment: <c>platform</c> or <c>branch</c>.</summary>
public enum AccessLevel
{
    Platform,
    Branch,
}

/// <summary>
/// Prepares the request's <c>IScopeContext</c>: the active branch from <c>X-Branch-Id</c>
/// once it is proven the caller may work there. Called once per authenticated request by the host's
/// middleware, before authorization.
/// </summary>
public interface IScopeContextInitializer
{
    /// <summary>Fails with 403 <c>identity.scope.branch_not_accessible</c> when the caller may not work in
    /// <paramref name="activeBranchId"/>. While the Guardian portal is closed it fails with 403 <c>identity.guardian_portal.closed</c>
    /// for whoever is only a guardian, and for a guardian with a staff role when <paramref name="isOfGuardianPortal"/>: the route is one
    /// of that portal.</summary>
    Task<SharedKernel.Result> InitializeAsync(Guid? activeBranchId, bool isOfGuardianPortal, CancellationToken ct = default);

    /// <summary>Set once initialized: the user signed in with a temporary password and must change it before
    /// anything else.</summary>
    bool MustChangePassword { get; }
}
