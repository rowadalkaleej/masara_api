using BuildingBlocks;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Reports;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Reports;

/// <summary>For the guardians of the child alone, by the rule of their other pages. A member of the staff who reads the report opens it for nobody.</summary>
internal sealed class OpenGuardianReportHandler(
    IepDbContext db, IepAccess access, GuardianReportReads reports, ReportWrites writes, TimeProvider clock) : ICommandHandler<OpenGuardianReportCommand, GuardianReport>
{
    public async Task<Result<GuardianReport>> HandleAsync(OpenGuardianReportCommand command, CancellationToken ct = default)
    {
        Result<ProgressReport> found = await FindAsync();
        if (found.IsSuccess && !await HasOpenedAsync())
        {
            // Two requests of the same guardian at once keep one opening. While this one waited, the student can have been erased, or the guardian have lost
            // their access.
            await db.Database.LockAsync(IepLocks.Student, command.StudentId, ct);
            found = await FindAsync();
            if (found.IsSuccess && !await HasOpenedAsync())
            {
                DateTimeOffset now = clock.GetUtcNow();
                db.ReportOpenings.Add(ReportOpening.Of(command.ReportId, writes.UserId, now));
                writes.Log(found.Value!, IepHistoryKind.ReportOpened, now);
                db.Outbox().Enqueue(new ProgressReportOpened(Guid.CreateVersion7(), now, command.ReportId, command.StudentId, writes.UserId));
                await db.SaveChangesAsync(ct);
            }
        }

        return found.IsFailure ? found.Error : await reports.ItemAsync(found.Value!, ct);

        async Task<Result<ProgressReport>> FindAsync() => await access.OwnChildAsync(command.StudentId, ct) is null ? IepErrors.StudentNotFound
            : await reports.PublishedOf([command.StudentId]).SingleOrDefaultAsync(r => r.Id == command.ReportId, ct) is { } report ? report
            : IepErrors.ReportNotFound;

        Task<bool> HasOpenedAsync() => db.ReportOpenings.AnyAsync(o => o.ReportId == command.ReportId && o.GuardianId == writes.UserId, ct);
    }
}

internal sealed class ListGuardianReportsHandler(IepDbContext db, IepAccess access, GuardianReportReads reports, ICurrentUser user)
    : IQueryHandler<ListGuardianReportsQuery, IReadOnlyList<GuardianReportSummary>>
{
    public async Task<Result<IReadOnlyList<GuardianReportSummary>>> HandleAsync(ListGuardianReportsQuery query, CancellationToken ct = default)
    {
        if (await access.OwnChildAsync(query.StudentId, ct) is not { } student)
        {
            return IepErrors.StudentNotFound;
        }

        Guid me = user.UserId ?? Guid.Empty;
        return Result.Success<IReadOnlyList<GuardianReportSummary>>(await reports.PublishedOf([student.Id])
            .OrderByDescending(r => r.PublishedAt).ThenByDescending(r => r.Id)
            .Select(r => new GuardianReportSummary(
                r.Id, r.FirstDay, r.LastDay, r.PublishedAt!.Value, db.ReportOpenings.Any(o => o.ReportId == r.Id && o.GuardianId == me))).ToListAsync(ct));
    }
}

internal sealed class ListUnopenedReportsHandler(IepDbContext db, IStudentDirectory students, GuardianReportReads reports, ICurrentUser user)
    : IQueryHandler<ListUnopenedReportsQuery, IReadOnlyList<UnopenedReport>>
{
    public async Task<Result<IReadOnlyList<UnopenedReport>>> HandleAsync(ListUnopenedReportsQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        Guid[] children = [.. await students.GetChildrenAsync(me, ct)];
        return Result.Success<IReadOnlyList<UnopenedReport>>(await reports.PublishedOf(children)
            .Where(r => !db.ReportOpenings.Any(o => o.ReportId == r.Id && o.GuardianId == me))
            .OrderBy(r => r.PublishedAt).ThenBy(r => r.Id)
            .Join(db.Ieps, r => r.IepId, i => i.Id, (r, i) => new UnopenedReport(i.StudentId, r.Id, r.FirstDay, r.LastDay)).ToListAsync(ct));
    }
}

/// <summary>Tells every guardian who sees the student, also outside the app, each time that a report is published. Not who opened it by now.</summary>
internal sealed class ReportPublishedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<ProgressReportPublished>
{
    public async Task HandleAsync(ProgressReportPublished e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        Guid[] opened = await db.ReportOpenings.Where(o => o.ReportId == e.ReportId).Select(o => o.GuardianId).ToArrayAsync(ct);
        await messages.OfReportAsync(e.StudentId, e.ReportId, opened, ct);
    }
}

/// <summary>Who opened the report does not have to open the message about it as well. It takes the lock, so the message is there already or is not sent any
/// more.</summary>
internal sealed class ReportOpenedHandler(IepWorkWrites work, INotificationMarks marks) : IIntegrationEventHandler<ProgressReportOpened>
{
    public async Task HandleAsync(ProgressReportOpened e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await marks.MarkReadAsync(
            e.GuardianId, [NotificationTemplateKeys.IepReportPublished], IepMessageWrites.ReportLinkTo(e.StudentId, e.ReportId), [e.ReportId], e.OccurredAtUtc, ct);
    }
}
