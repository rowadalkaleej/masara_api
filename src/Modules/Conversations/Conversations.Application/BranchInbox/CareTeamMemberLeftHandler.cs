using BuildingBlocks.Events;
using Conversations.Application.Core;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.BranchInbox;

/// <summary>Removes someone who left the care team from the conversations about that student. Their access has ended already; this
/// is what keeps it from coming back with the care team: a Supervisor adds them again. Someone who was added again since
/// they left stays, and so does everyone who only lost the branch.</summary>
internal sealed class CareTeamMemberLeftHandler(
    ConversationsDbContext db, ConversationAccess access, MemberWrites members, ICareTeamDirectory careTeams, TimeProvider clock)
    : IIntegrationEventHandler<CareTeamMemberLeft>
{
    public async Task HandleAsync(CareTeamMemberLeft e, CancellationToken ct)
    {
        // All of them, not only where they are a member: someone may be adding them right now. In one order, so that two at the
        // same time do not wait for each other.
        Guid[] about = await db.Conversations.Where(c => c.StudentId == e.StudentId && c.HiddenAt == null).OrderBy(c => c.Id).Select(c => c.Id).ToArrayAsync(ct);
        foreach (Guid id in about)
        {
            await access.LockAsync(id, ct);
        }

        // Read only now: one of them may have been moved or hidden while this waited.
        List<Conversation> memberOf = await db.Conversations.Include(c => c.Participants)
            .Where(c => about.Contains(c.Id) && c.StudentId == e.StudentId && c.HiddenAt == null
                && c.Participants.Any(p => p.UserId == e.UserId && p.RemovedAt == null))
            .OrderBy(c => c.Id).ToListAsync(ct);
        if (memberOf.Count == 0)
        {
            return;
        }

        bool isBack = (await careTeams.GetMembersAsync([e.StudentId], ct)).Any(m => m.UserId == e.UserId);
        foreach (Conversation conversation in memberOf)
        {
            if (conversation.FindAdded(e.UserId) is { } member && (!isBack || member.AddedAt <= e.OccurredAtUtc))
            {
                member.Remove(e.By, clock.GetUtcNow());
                members.TellAfterCommit(conversation, removed: e.UserId);
            }
        }
    }
}
