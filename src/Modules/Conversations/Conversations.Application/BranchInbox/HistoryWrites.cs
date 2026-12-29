using BuildingBlocks.Behaviors;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>What the actions on a whole conversation share. The handler saves.</summary>
internal sealed class HistoryWrites(
    ConversationsDbContext db, ConversationAccess access, IStudentDirectory students, TypingState typing, AfterCommit afterCommit)
{
    /// <summary>The conversation, for someone who may act on its history.</summary>
    public async Task<Result<Conversation>> FindAsync(Guid id, CancellationToken ct) => await ForKeeperAsync(await access.FindToChangeAsync(id, ct), ct);

    /// <summary>The conversation, opened for the change, for someone who may act on its history.</summary>
    public async Task<Result<Conversation>> OpenAsync(Guid id, CancellationToken ct) => await ForKeeperAsync(await access.OpenAsync(id, ct), ct);

    /// <summary>The other students whom the guardian who opened it has access to now, also those who left the school. Not a suspended one: the guardian would lose
    /// it. None for a conversation that belongs to its student.</summary>
    public async Task<IReadOnlySet<Guid>> StudentsToMoveToAsync(Conversation conversation, CancellationToken ct) =>
        await BelongsToItsStudentAsync(conversation, ct) ? new HashSet<Guid>() : await OthersOfOpenerAsync(conversation, ct);

    /// <summary>Whether it can go to this student now, or why not.</summary>
    public async Task<Result> MayMoveToAsync(Conversation conversation, Guid studentId, CancellationToken ct) =>
        await BelongsToItsStudentAsync(conversation, ct) ? ConversationsErrors.MoveStudentNotAllowed
        : (await OthersOfOpenerAsync(conversation, ct)).Contains(studentId) ? Result.Success()
        : (await students.GetSuspendedChildrenAsync(conversation.OpenedBy, ct)).Contains(studentId) ? ConversationsErrors.StudentSuspended
        : ConversationsErrors.MoveStudentNotAllowed;

    /// <summary>What was said of who is writing is forgotten, so that everyone is asked again who they are.</summary>
    public void StopTypingAfterCommit(Conversation conversation) => afterCommit.Add(() => typing.Forget(conversation.Id));

    private async Task<IReadOnlySet<Guid>> OthersOfOpenerAsync(Conversation conversation, CancellationToken ct) =>
        (await students.GetStudentsWithAccessAsync(conversation.OpenedBy, ct)).Where(id => id != conversation.StudentId).ToHashSet();

    /// <summary>It goes to no other student: an activity request, a report discussion and a report request with a report say what this one works on, and a question
    /// that a Supervisor started was written for the guardians of this one.</summary>
    private async Task<bool> BelongsToItsStudentAsync(Conversation conversation, CancellationToken ct) =>
        await db.ActivityRequests.AnyAsync(r => r.ConversationId == conversation.Id, ct)
        || await db.ReportDiscussions.AnyAsync(d => d.ConversationId == conversation.Id, ct)
        || await db.ReportRequestLinks.AnyAsync(l => l.ConversationId == conversation.Id && l.RemovedAt == null, ct)
        || await IsQuestionOfSupervisorAsync(conversation, ct);

    /// <summary>Whoever wrote the first message of a question started it.</summary>
    private async Task<bool> IsQuestionOfSupervisorAsync(Conversation conversation, CancellationToken ct)
    {
        Guid supervisors = conversation.Participants.Single(p => p.Source == ParticipantSources.Supervisors).Id;
        return await db.InboxEntries.AnyAsync(e => e.ConversationId == conversation.Id && e.Kind == ConversationKind.Question, ct)
            && await db.Messages.Where(m => m.ConversationId == conversation.Id).OrderBy(m => m.SentAt).ThenBy(m => m.Id).Select(m => m.ParticipantId)
                .FirstOrDefaultAsync(ct) == supervisors;
    }

    private async Task<Result<Conversation>> ForKeeperAsync(Result<(Conversation Conversation, Participant Caller)> found, CancellationToken ct) =>
        found.IsFailure ? found.Error
        : !await access.MayActOnHistoryAsync(found.Value.Conversation, ct) ? ConversationsErrors.HistoryNotAllowed
        : await access.MayChangeAsync(found.Value.Conversation, ct) is { IsFailure: true } refused ? refused.Error
        : found.Value.Conversation;
}
