using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

// What the job does to one conversation. Nobody asks for it over HTTP, so the commands are not in the Contracts.

/// <summary>Closes the conversation if it still waits for a guardian and has waited long enough. An activity request stays open until the last
/// date of its activities is over. While the student is suspended no guardian can answer, so the time counts from the end of that.</summary>
internal sealed record CloseUnansweredCommand(Guid ConversationId) : ICommand;

internal sealed class CloseUnansweredHandler(
    ConversationsDbContext db, BranchInboxWrites inbox, IStudentDirectory students, BranchClockReads branchClock, TimeProvider clock)
    : ICommandHandler<CloseUnansweredCommand>
{
    public async Task<Result> HandleAsync(CloseUnansweredCommand command, CancellationToken ct = default)
    {
        Conversation conversation = await db.Conversations.Include(c => c.Participants).SingleAsync(c => c.Id == command.ConversationId, ct);
        StudentSummary? student = (await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault();
        if (student is { IsSuspended: true } || student?.SuspensionEndedAt > clock.GetUtcNow() - InboxEntry.ClosesAfter
            || await HasDateToComeAsync(conversation, student, ct))
        {
            return Result.Success();
        }

        await inbox.ChangeAsync(conversation, entry => entry.CloseIfUnanswered(clock.GetUtcNow()), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Whether an activity is for today or later, in the branch of the student.</summary>
    private async Task<bool> HasDateToComeAsync(Conversation conversation, StudentSummary? student, CancellationToken ct) =>
        student is not null
            && await db.ActivityRequests.Where(r => r.ConversationId == conversation.Id).SelectMany(r => r.Activities).MaxAsync(a => a.DueOn, ct) is { } last
            && last >= await branchClock.TodayAsync(student.BranchId, ct);
}

/// <summary>Has the Supervisors reminded, once, that the conversation is overdue, if it still waits for them since then. The
/// open inboxes of everyone who sees the mark are told with it.</summary>
internal sealed record TellOverdueCommand(Guid ConversationId, DateTimeOffset WaitingSince) : ICommand;

internal sealed class TellOverdueHandler(ConversationsDbContext db, BranchInboxWrites inbox, LiveWrites live, TimeProvider clock) : ICommandHandler<TellOverdueCommand>
{
    public async Task<Result> HandleAsync(TellOverdueCommand command, CancellationToken ct = default)
    {
        Conversation conversation = await db.Conversations.Include(c => c.Participants).SingleAsync(c => c.Id == command.ConversationId, ct);
        await inbox.ChangeAsync(conversation, entry =>
        {
            if (entry.TryMarkOverdueTold(command.WaitingSince))
            {
                db.Outbox().Enqueue(new ConversationOverdue(Guid.CreateVersion7(), clock.GetUtcNow(), conversation.Id));
                LiveEvent told = new(LiveEventNames.ConversationOverdue, new LiveConversationOverdue(conversation.Id));
                live.TellAfterCommit(conversation, reader =>
                    reader.Source is ParticipantSources.Supervisors or ParticipantSources.OrganizationAdministrators ? told : null);
            }
        }, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
