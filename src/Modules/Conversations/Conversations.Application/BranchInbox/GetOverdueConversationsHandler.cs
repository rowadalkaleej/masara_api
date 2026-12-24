using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Conversations.Contracts;
using Identity.Contracts.Users;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

internal sealed class GetOverdueConversationsHandler(IUserDirectory users, IOverdueConversations overdue, ICurrentUser currentUser)
    : IQueryHandler<GetOverdueConversationsQuery, IReadOnlyList<OverdueConversation>>
{
    public async Task<Result<IReadOnlyList<OverdueConversation>>> HandleAsync(GetOverdueConversationsQuery query, CancellationToken ct = default)
    {
        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(currentUser.UserId ?? Guid.Empty, ct);
        return held.IsHeadSupervisor || held.SupervisorBranchIds.Contains(query.BranchId)
            ? Result.Success(await overdue.GetAsync(query.BranchId, ct))
            : ScopeErrors.NotFound;
    }
}
