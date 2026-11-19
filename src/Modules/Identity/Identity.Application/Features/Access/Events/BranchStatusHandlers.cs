using BuildingBlocks.Events;
using Identity.Infrastructure.Access;
using Organization.Contracts.Branches;

namespace Identity.Application.Features.Access.Events;

/// <summary>A branch was deactivated or reactivated: users assigned there get their permissions rebuilt on
/// their next request, so access to an inactive branch stops at once (BR-008).</summary>
internal sealed class BranchDeactivatedHandler(AccessStamps stamps) : IIntegrationEventHandler<BranchDeactivated>
{
    public Task HandleAsync(BranchDeactivated @event, CancellationToken ct) => stamps.BumpUsersInBranchAsync(@event.BranchId, ct);
}

internal sealed class BranchActivatedHandler(AccessStamps stamps) : IIntegrationEventHandler<BranchActivated>
{
    public Task HandleAsync(BranchActivated @event, CancellationToken ct) => stamps.BumpUsersInBranchAsync(@event.BranchId, ct);
}
