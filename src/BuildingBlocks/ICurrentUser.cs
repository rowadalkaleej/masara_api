namespace BuildingBlocks;

/// <summary>
/// The authenticated caller, as seen by a module: who (<c>sub</c>) and which sign-in session (<c>sid</c>).
/// Permissions are deliberately not here; they depend on the active branch and come from
/// <see cref="Scope.IScopeContext"/>. The HTTP-backed implementation lives in <c>Api</c>; modules never see
/// <c>HttpContext</c>.
/// </summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    Guid? SessionId { get; }
    bool IsAuthenticated { get; }
}
