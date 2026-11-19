using SharedKernel;

namespace Identity.Domain.Access;

/// <summary>
/// "This user holds this role in this scope" (BR-IAM-005). <see cref="ScopeId"/> is the company or branch
/// id, null at Platform scope. Deleted on revocation; the audit log and the <c>RoleUnassigned</c> security
/// event keep the history. Branch ids are validated through Organization's directory, not a foreign key.
/// </summary>
internal sealed class UserRoleAssignment : IAuditable
{
    // EF Core.
    private UserRoleAssignment()
    {
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid RoleId { get; private set; }
    public ScopeType ScopeType { get; private set; }
    public Guid? ScopeId { get; private set; }
    public DateTimeOffset AssignedAt { get; private set; }
    public Guid? AssignedBy { get; private set; }

    public static UserRoleAssignment Create(
        Guid userId, Guid roleId, ScopeType scopeType, Guid? scopeId, Guid? assignedBy, DateTimeOffset now)
    {
        bool isPlatform = scopeType == ScopeType.Platform;
        if (isPlatform == scopeId.HasValue)
        {
            throw new ArgumentException("A platform assignment has no scope id; any other assignment has one.", nameof(scopeId));
        }

        return new UserRoleAssignment
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            RoleId = roleId,
            ScopeType = scopeType,
            ScopeId = scopeId,
            AssignedAt = now,
            AssignedBy = assignedBy,
        };
    }
}
