using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Organization.Contracts.Directory;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>What happens to the conversations of the branch inboxes because time passes, and what no event has done for students who
/// left the school. Each one is a command of its own,
/// which looks again before it changes anything: running twice changes nothing more, and one that fails holds up no other
/// and is tried again on the next run. So is a branch whose overdue conversations cannot be worked out.</summary>
internal sealed partial class BranchInboxJob(
    ConversationsDbContext db, IStudentDirectory students, IBranchDirectory branches, ResponseTimeReads responseTime, OverdueReads overdue,
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<BranchInboxJob> logger) : IPeriodicJob
{
    public string Name => "conversations.branch-inbox";

    /// <summary>A hidden conversation changes no more, and nobody is told of it.</summary>
    private IQueryable<Conversation> Shown => db.Conversations.Where(c => c.HiddenAt == null);

    public async Task RunAsync(CancellationToken ct)
    {
        await CloseForStudentsWhoLeftAsync(ct);
        await CloseUnansweredAsync(ct);
        await TellOverdueAsync(ct);
    }

    /// <summary>They are closed as soon as the student leaves; here are those of whom that was missed, or who left before
    /// conversations closed by it.</summary>
    private async Task CloseForStudentsWhoLeftAsync(CancellationToken ct)
    {
        Guid[] open = await db.InboxEntries.AsNoTracking().Where(e => e.Status != ConversationStatus.Closed)
            .Join(Shown, e => e.ConversationId, c => c.Id, (_, c) => c.StudentId).Distinct().ToArrayAsync(ct);
        foreach (StudentSummary left in (await students.GetAsync(open, ct)).Where(s => !s.IsApplicantOrEnrolled))
        {
            await TryAsync(left.Id, new CloseForStudentWhoLeftCommand(left.Id), ct);
        }
    }

    private async Task CloseUnansweredAsync(CancellationToken ct)
    {
        DateTimeOffset cutoff = clock.GetUtcNow() - InboxEntry.ClosesAfter;
        Guid[] unanswered = await db.InboxEntries.AsNoTracking()
            .Where(e => e.Status == ConversationStatus.WaitingForGuardian && e.WaitingSince <= cutoff)
            .Join(Shown, e => e.ConversationId, c => c.Id, (_, c) => c.Id).ToArrayAsync(ct);
        foreach (Guid id in unanswered)
        {
            await TryAsync(id, new CloseUnansweredCommand(id), ct);
        }
    }

    /// <summary>Only within the <see cref="ReminderHours"/> of the branch: what becomes overdue outside them is told by the first
    /// run within them, if it still waits then. Not in a deactivated branch, whose Supervisors cannot open the conversation:
    /// they are told once it is active again.</summary>
    private async Task TellOverdueAsync(CancellationToken ct)
    {
        // Working days take at least as many days, less the hour or so by which a change of the clock can shorten one. Nothing
        // has waited for longer than there are dates.
        DateTimeOffset now = clock.GetUtcNow();
        if (await responseTime.WorkingDaysAsync(ct) is not { } allowed || allowed > (now - DateTimeOffset.MinValue).Days)
        {
            return;
        }

        DateTimeOffset cutoff = now.AddDays(1 - allowed);
        var waiting = await db.InboxEntries.AsNoTracking()
            .Where(e => e.Status == ConversationStatus.WaitingForSupervisor && !e.IsOverdueTold && e.WaitingSince <= cutoff)
            .Join(Shown, e => e.ConversationId, c => c.Id, (e, c) => new { c.Id, c.StudentId, e.WaitingSince })
            .ToListAsync(ct);
        var active = (await branches.GetAllAsync(ct)).Where(b => b.IsActive).Select(b => b.Id).ToHashSet();
        IEnumerable<StudentSummary> about = (await students.GetAsync(waiting.Select(w => w.StudentId), ct)).Where(s => active.Contains(s.BranchId));
        foreach (var inBranch in waiting.Join(about, w => w.StudentId, s => s.Id, (w, s) => new { w.Id, w.WaitingSince, s.BranchId }).GroupBy(w => w.BranchId))
        {
            var since = inBranch.ToDictionary(w => w.Id, w => w.WaitingSince);
            foreach (Guid id in await ToTellInAsync(inBranch.Key, since, ct))
            {
                await TryAsync(id, new TellOverdueCommand(id, since[id]), ct);
            }
        }
    }

    /// <summary>The overdue ones, while the branch may be reminded. None when it cannot be worked out, so that the other
    /// branches are still looked at.</summary>
    private async Task<IReadOnlySet<Guid>> ToTellInAsync(Guid branchId, IReadOnlyDictionary<Guid, DateTimeOffset> waiting, CancellationToken ct)
    {
        try
        {
            return await overdue.MayRemindNowAsync(branchId, ct) ? await overdue.AmongAsync(branchId, waiting, ct) : new HashSet<Guid>();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogBranchFailed(logger, branchId, ex);
            return new HashSet<Guid>();
        }
    }

    private async Task TryAsync<TCommand>(Guid id, TCommand command, CancellationToken ct)
        where TCommand : ICommand
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ICommandHandler<TCommand>>().HandleAsync(command, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFailed(logger, typeof(TCommand).Name, id, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Command} failed for {Id}; it is tried again on the next run.")]
    private static partial void LogFailed(ILogger logger, string command, Guid id, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Working out what is overdue failed for branch {BranchId}; it is tried again on the next run.")]
    private static partial void LogBranchFailed(ILogger logger, Guid branchId, Exception exception);
}
