using BuildingBlocks.Behaviors;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Domain;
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

    /// <summary>The other students whom the guardian who opened it has access to now, also those who left the school. None for an
    /// activity request, a report discussion and a report request with a report: they say what this student works on. Not a suspended one either: the guardian would lose it.</summary>
    public async Task<IReadOnlySet<Guid>> StudentsToMoveToAsync(Conversation conversation, CancellationToken ct) =>
        await IsAboutWorkAsync(conversation, ct)
            ? new HashSet<Guid>()
            : (await students.GetStudentsWithAccessAsync(conversation.OpenedBy, ct)).Where(id => id != conversation.StudentId).ToHashSet();

    /// <summary>Whether it can go to this student now, or why not.</summary>
    public async Task<Result> MayMoveToAsync(Conversation conversation, Guid studentId, CancellationToken ct) =>
        (await StudentsToMoveToAsync(conversation, ct)).Contains(studentId) ? Result.Success()
        : !await IsAboutWorkAsync(conversation, ct) && (await students.GetSuspendedChildrenAsync(conversation.OpenedBy, ct)).Contains(studentId)
            ? ConversationsErrors.StudentSuspended
        : ConversationsErrors.MoveStudentNotAllowed;

    /// <summary>What was said of who is writing is forgotten, so that everyone is asked again who they are.</summary>
    public void StopTypingAfterCommit(Conversation conversation) => afterCommit.Add(() => typing.Forget(conversation.Id));

    private async Task<bool> IsAboutWorkAsync(Conversation conversation, CancellationToken ct) =>
        await db.ActivityRequests.AnyAsync(r => r.ConversationId == conversation.Id, ct)
        || await db.ReportDiscussions.AnyAsync(d => d.ConversationId == conversation.Id, ct)
        || await db.ReportRequestLinks.AnyAsync(l => l.ConversationId == conversation.Id && l.RemovedAt == null, ct);

    private async Task<Result<Conversation>> ForKeeperAsync(Result<(Conversation Conversation, Participant Caller)> found, CancellationToken ct) =>
        found.IsFailure ? found.Error
        : !await access.MayActOnHistoryAsync(found.Value.Conversation, ct) ? ConversationsErrors.HistoryNotAllowed
        : await access.MayChangeAsync(found.Value.Conversation, ct) is { IsFailure: true } refused ? refused.Error
        : found.Value.Conversation;
}
