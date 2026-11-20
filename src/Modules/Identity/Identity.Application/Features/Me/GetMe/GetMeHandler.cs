using BuildingBlocks;
using BuildingBlocks.Messaging;
using Identity.Contracts.Me;
using Identity.Domain;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Me.GetMe;

internal sealed class GetMeHandler(IdentityModuleDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetMeQuery, MeResponse>
{
    public async Task<Result<MeResponse>> HandleAsync(GetMeQuery query, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return IdentityErrors.UserNotFound;
        }

        MeResponse? me = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new MeResponse(
                u.Id,
                u.FullName,
                u.Email ?? string.Empty,
                u.PhoneNumber,
                u.PreferredLanguage,
                u.ProfileImageKey != null,
                u.MustChangePassword))
            .SingleOrDefaultAsync(ct);

        return me is null ? IdentityErrors.UserNotFound : me;
    }
}
