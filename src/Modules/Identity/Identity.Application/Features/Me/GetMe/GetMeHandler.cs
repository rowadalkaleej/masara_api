using BuildingBlocks;
using BuildingBlocks.Messaging;
using Identity.Application.Features.Me.Profile;
using Identity.Contracts.Me;
using Identity.Domain;
using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Me.GetMe;

internal sealed class GetMeHandler(IdentityModuleDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetMeQuery, MeResponse>
{
    public async Task<Result<MeResponse>> HandleAsync(GetMeQuery query, CancellationToken ct = default)
    {
        ApplicationUser? user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == currentUser.UserId, ct);
        return user is null ? IdentityErrors.UserNotFound : user.ToMe();
    }
}
