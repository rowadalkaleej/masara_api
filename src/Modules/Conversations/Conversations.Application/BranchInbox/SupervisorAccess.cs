using BuildingBlocks;
using Identity.Contracts.Users;

namespace Conversations.Application.BranchInbox;

/// <summary>Whether the signed-in user acts as a Supervisor in a branch, where no student is asked about (see
/// <see cref="SupervisorsSource"/> for a conversation).</summary>
internal sealed class SupervisorAccess(IUserDirectory users, ICurrentUser currentUser)
{
    /// <summary>Whether they are a Supervisor of this branch, or the Head Supervisor.</summary>
    public async Task<bool> IsSupervisorOfAsync(Guid branchId, CancellationToken ct) =>
        currentUser.UserId is { } me && await users.GetSpecialEducationScopeAsync(me, ct) is { } held
        && (held.IsHeadSupervisor || held.SupervisorBranchIds.Contains(branchId));

    /// <summary>Whether they are a Supervisor of this branch themselves. The Head Supervisor is not one by that role.</summary>
    public async Task<bool> IsAssignedToAsync(Guid branchId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await users.GetSpecialEducationScopeAsync(me, ct)).SupervisorBranchIds.Contains(branchId);

    public async Task<bool> IsHeadSupervisorAsync(CancellationToken ct) =>
        currentUser.UserId is { } me && await users.GetSpecialEducationScopeAsync(me, ct) is { IsHeadSupervisor: true };
}
