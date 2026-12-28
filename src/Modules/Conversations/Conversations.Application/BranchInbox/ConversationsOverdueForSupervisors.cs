using Conversations.Domain.BranchInbox;
using Conversations.Infrastructure.Persistence;
using Iep.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.BranchInbox;

/// <summary>For the attention list, by the same rule as <see cref="OverdueReads"/>. It asks no other module.</summary>
internal sealed class ConversationsOverdueForSupervisors(ConversationsDbContext db, ResponseTimeReads responseTime, TimeProvider clock) : IOverdueForSupervisors
{
    public async Task<IReadOnlyList<WaitingConversation>> GetWaitingAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default) =>
        await db.Conversations.Where(c => c.HiddenAt == null && studentIds.Contains(c.StudentId))
            .Join(db.InboxEntries.Where(e => e.Status == ConversationStatus.WaitingForSupervisor), c => c.Id, e => e.ConversationId,
                (c, e) => new WaitingConversation(c.Id, c.StudentId, e.WaitingSince)).ToListAsync(ct);

    public async Task<IReadOnlySet<Guid>> GetOverdueAsync(
        IReadOnlyCollection<WaitingConversation> waiting, TimeZoneInfo zone, IReadOnlyCollection<DateOnly> workingDates, CancellationToken ct = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        return await responseTime.WorkingDaysAsync(ct) is { } allowed
            ? waiting.Where(w => WorkingDays.Between(w.WaitingSince, now, zone, workingDates) >= allowed).Select(w => w.ConversationId).ToHashSet()
            : new HashSet<Guid>();
    }
}
