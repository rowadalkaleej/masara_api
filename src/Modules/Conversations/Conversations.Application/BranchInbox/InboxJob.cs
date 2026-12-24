using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using Conversations.Domain.BranchInbox;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Organization.Contracts.Directory;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>What happens to the conversations of the branch inboxes because time passes. Each one is a command of its own,
/// which looks again before it changes anything: running twice changes nothing more, and one that fails holds up no other
/// and is tried again on the next run.</summary>
internal sealed partial class InboxJob(
    ConversationsDbContext db, IStudentDirectory students, IBranchDirectory branches, OverdueReads overdue, IServiceScopeFactory scopes,
    TimeProvider clock, ILogger<InboxJob> logger) : IPeriodicJob
{
    public string Name => "conversations.branch-inbox";

    public async Task RunAsync(CancellationToken ct)
    {
        await CloseUnansweredAsync(ct);
        await TellOverdueAsync(ct);
    }

    private async Task CloseUnansweredAsync(CancellationToken ct)
    {
        DateTimeOffset lastAnswered = clock.GetUtcNow() - InboxEntry.ClosesAfter;
        Guid[] unanswered = await db.InboxEntries.AsNoTracking()
            .Where(e => e.Status == ConversationStatus.WaitingForGuardian && e.WaitingSince <= lastAnswered)
            .Select(e => e.ConversationId).ToArrayAsync(ct);
        foreach (Guid id in unanswered)
        {
            await TryAsync(id, new CloseUnansweredCommand(id), ct);
        }
    }

    /// <summary>Not in a deactivated branch, whose Supervisors cannot open the conversation: they are told once it is active
    /// again.</summary>
    private async Task TellOverdueAsync(CancellationToken ct)
    {
        var waiting = await db.InboxEntries.AsNoTracking()
            .Where(e => e.Status == ConversationStatus.WaitingForSupervisor && !e.IsOverdueTold)
            .Join(db.Conversations, e => e.ConversationId, c => c.Id, (e, c) => new { c.Id, c.StudentId, e.WaitingSince })
            .ToListAsync(ct);
        var active = (await branches.GetAllAsync(ct)).Where(b => b.IsActive).Select(b => b.Id).ToHashSet();
        IEnumerable<StudentSummary> about = (await students.GetAsync(waiting.Select(w => w.StudentId), ct)).Where(s => active.Contains(s.BranchId));
        foreach (var inBranch in waiting.Join(about, w => w.StudentId, s => s.Id, (w, s) => new { w.Id, w.WaitingSince, s.BranchId }).GroupBy(w => w.BranchId))
        {
            var since = inBranch.ToDictionary(w => w.Id, w => w.WaitingSince);
            foreach (Guid id in await overdue.AmongAsync(inBranch.Key, since, ct))
            {
                await TryAsync(id, new TellOverdueCommand(id, since[id]), ct);
            }
        }
    }

    private async Task TryAsync<TCommand>(Guid conversationId, TCommand command, CancellationToken ct)
        where TCommand : ICommand
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ICommandHandler<TCommand>>().HandleAsync(command, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFailed(logger, typeof(TCommand).Name, conversationId, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Command} failed for conversation {ConversationId}; it is tried again on the next run.")]
    private static partial void LogFailed(ILogger logger, string command, Guid conversationId, Exception exception);
}
