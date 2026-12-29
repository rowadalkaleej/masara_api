using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Iep.Application.Features.Ieps;
using Iep.Infrastructure.Persistence;
using Notifications.Contracts;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Iep.Application.Features.Schedules;

/// <summary>That sessions need a decision because of a Day off or an absence is handled once none of them does. They stop needing one in many ways, and with the end
/// of the day without anybody doing something, so it goes by what it finds.</summary>
internal sealed class TimeOffHandledJob(ICommandHandler<MarkTimeOffHandledCommand> mark) : IPeriodicJob
{
    public string Name => "iep.time-off-handled";

    public Task RunAsync(CancellationToken ct) => mark.HandleAsync(new MarkTimeOffHandledCommand(), ct);
}

/// <summary>Nobody asks for it over HTTP, so it is not in the Contracts.</summary>
internal sealed record MarkTimeOffHandledCommand : ICommand;

/// <summary>The notifications of every branch have the same link, so what still waits is worked out for all of them together. With the locks that whoever tells takes
/// too: time off that is told meanwhile would be marked.</summary>
internal sealed class MarkTimeOffHandledHandler(IepDbContext db, IBranchDirectory branches, ReschedulingReads rescheduling, INotificationMarks marks)
    : ICommandHandler<MarkTimeOffHandledCommand>
{
    public async Task<Result> HandleAsync(MarkTimeOffHandledCommand command, CancellationToken ct = default)
    {
        Guid[] all = [.. (await branches.GetAllAsync(ct)).Select(b => b.Id)];
        await db.Database.LockManyAsync(IepLocks.ClassSchedule, all, ct);
        HashSet<Guid> waiting = [];
        foreach (Guid branch in all)
        {
            waiting.UnionWith((await rescheduling.InAsync(branch, ct)).SelectMany(s => s.Causes).Select(c => c.TimeOffId).OfType<Guid>());
        }

        foreach (string key in new[] { NotificationTemplateKeys.IepDayOffSessions, NotificationTemplateKeys.IepAbsenceSessions })
        {
            await marks.MarkHandledExceptAsync(key, ReschedulingMessageWrites.Link, waiting, ct);
        }

        return Result.Success();
    }
}
