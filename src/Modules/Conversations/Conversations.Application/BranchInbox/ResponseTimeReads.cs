using BuildingBlocks;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.BranchInbox;

internal sealed class ResponseTimeReads(ConversationsDbContext db, IUserDirectory users, ICurrentUser currentUser)
{
    /// <summary>What was set, or what is suggested while nobody has set it.</summary>
    public async Task<ResponseTime> GetAsync(CancellationToken ct) =>
        Details(await db.ResponseTime.AsNoTracking().SingleOrDefaultAsync(ct) ?? ResponseTimeSetting.Default());

    /// <summary>In working days. Null when it was left empty.</summary>
    public async Task<int?> WorkingDaysAsync(CancellationToken ct) => (await GetAsync(ct)).WorkingDays;

    public static ResponseTime Details(ResponseTimeSetting setting) => new(setting.WorkingDays, setting.Version);

    /// <summary>Whether the signed-in user is a Supervisor, of whichever branch, or the Head Supervisor.</summary>
    public async Task<bool> IsCallerASupervisorAsync(CancellationToken ct) =>
        currentUser.UserId is { } me && await users.GetSpecialEducationScopeAsync(me, ct) is { } held
        && (held.IsHeadSupervisor || held.SupervisorBranchIds.Count > 0);
}
