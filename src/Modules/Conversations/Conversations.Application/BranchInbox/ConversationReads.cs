using BuildingBlocks.Pagination;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Conversations as they are returned, with the names of the student and of the people in them.</summary>
internal sealed class ConversationReads(
    ConversationsDbContext db, ConversationAccess access, IStudentDirectory students, PeopleReads people, MessageReads messages, PresenceReads presence,
    OverdueReads overdue, MemberReads members, ActivityReads activities, ReportDiscussionReads reports, ReportRequestReads requests)
{
    /// <summary>The conversation for someone who takes part in it as <paramref name="caller"/>. About the student they were found to
    /// have it for: it may have been moved to another one since.</summary>
    public async Task<ConversationDetails> DetailsAsync(Conversation conversation, Participant caller, CancellationToken ct)
    {
        Guid id = conversation.Id;
        var entry = await db.InboxEntries.AsNoTracking().Where(e => e.ConversationId == id).Select(e => new { e.Kind, e.Status }).SingleAsync(ct);
        StudentSummary student = (await students.GetAsync([conversation.StudentId], ct)).Single();
        ConversationPerson? openedBy = (await people.GetAsync([conversation.OpenedBy], ct)).GetValueOrDefault(conversation.OpenedBy);
        ActivitiesShown? asked = await activities.InAsync(conversation, caller, ct);
        ReportDiscussionDetails? report = await reports.InAsync(id, ct);
        bool isWithdrawn = report is { IsWithdrawn: true };
        bool isReadOnly = conversation.IsHidden || student.IsSuspended;
        bool managesMembers = !isReadOnly && CareTeamMember.MayBeManagedBy(caller);
        return new ConversationDetails(
            id, entry.Kind.ToString(), new ConversationStudent(student.Id, student.FullNameAr, student.FullNameEn), student.BranchId,
            conversation.Title, entry.Status.ToString(), openedBy, conversation.OpenedAt,
            caller.CanWrite && !isWithdrawn && !student.IsSuspended, !student.IsSuspended && caller.Moderation.HasFlag(ParticipantModeration.HidesMessages), await access.MayReadAuditAsync(conversation, caller, ct),
            InboxEntry.MayBeClosedBy(caller) ? !isReadOnly && !isWithdrawn && entry.Status != ConversationStatus.Closed : null,
            await messages.InConversationAsync(id, caller, ct), await presence.SeenByAsync(conversation, caller, ct),
            managesMembers, managesMembers ? await members.InAsync(conversation, student, ct) : null,
            [.. (await members.LinesAsync(conversation, ct)).Concat(asked?.Lines ?? []).Concat(await requests.LinesAsync(id, ct)).OrderBy(l => l.At)],
            !isReadOnly && await access.MayActOnHistoryAsync(conversation, ct), conversation.IsHidden, asked?.Details, report,
            student.IsSuspended ? true : null);
    }

    /// <summary>The conversations about these students that <paramref name="takingPart"/> take part in, the one
    /// written in last first. Whether they are overdue is told only with <paramref name="overdueInBranch"/>, the branch whose
    /// inbox it is. Hidden ones are left out, or marked with <paramref name="withHidden"/>.</summary>
    public async Task<PageResponse<ConversationItem>> PageAsync(
        ParticipantPeople takingPart, IReadOnlySet<Guid> studentIds, Guid? overdueInBranch, bool withHidden, int page, int pageSize, CancellationToken ct)
    {
        (int p, int size) = PageResponse<ConversationItem>.Normalize(page, pageSize);
        Guid[] ids = [.. studentIds];
        (string source, Guid? userId) = takingPart;
        IQueryable<Conversation> conversations = db.Conversations.AsNoTracking()
            .Where(c => (withHidden || c.HiddenAt == null) && ids.Contains(c.StudentId)
                && c.Participants.Any(x => x.Source == source && x.UserId == userId && x.RemovedAt == null));
        int total = await conversations.CountAsync(ct);
        if (!PageWindow.TrySkip(p, size, out int skip))
        {
            return PageResponse<ConversationItem>.Empty(p, size, total);
        }

        var rows = await conversations
            .Join(db.InboxEntries, c => c.Id, e => e.ConversationId,
                (c, e) => new { c.Id, e.Kind, c.StudentId, c.Title, e.Status, c.OpenedAt, c.LastMessageAt, e.WaitingSince, IsHidden = c.HiddenAt != null })
            .OrderByDescending(r => r.LastMessageAt).ThenByDescending(r => r.Id).Skip(skip).Take(size).ToListAsync(ct);
        var about = (await students.GetAsync(rows.Select(r => r.StudentId), ct))
            .ToDictionary(s => s.Id, s => new ConversationStudent(s.Id, s.FullNameAr, s.FullNameEn));
        IReadOnlySet<Guid>? late = overdueInBranch is { } branchId
            ? await overdue.AmongAsync(branchId, rows.Where(r => r.Status == ConversationStatus.WaitingForSupervisor && !r.IsHidden)
                .ToDictionary(r => r.Id, r => r.WaitingSince), ct)
            : null;
        return new PageResponse<ConversationItem>(
            [
                .. rows.Select(r => new ConversationItem(
                    r.Id, r.Kind.ToString(), about[r.StudentId], r.Title, r.Status.ToString(), r.OpenedAt, r.LastMessageAt, late?.Contains(r.Id),
                    withHidden ? r.IsHidden : null)),
            ],
            p, size, total);
    }
}
