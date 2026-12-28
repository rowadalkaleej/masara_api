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
        Result<(StudentSummary Student, ProgressReport Report)> found = await FindAsync();
        if (found.IsSuccess && !await HasOpenedAsync(found.Value.Report))
        {
            // Two requests of the same guardian at once keep one opening. While this one waited, the student can have been erased, the guardian have lost
            // their access, or a newer version have been published.
            await db.Database.LockAsync(IepLocks.Student, command.StudentId, ct);
            found = await FindAsync();
            if (found.IsSuccess && !await HasOpenedAsync(found.Value.Report))
            {
                DateTimeOffset now = clock.GetUtcNow();
                ProgressReport report = found.Value.Report;
                db.ReportOpenings.Add(ReportOpening.Of(report.Id, writes.UserId, now));
                writes.Log(report, IepHistoryKind.ReportOpened, now);
                db.Outbox().Enqueue(new ProgressReportOpened(Guid.CreateVersion7(), now, report.Id, command.StudentId, writes.UserId));
                await db.SaveChangesAsync(ct);
            }
        }

        return found.IsFailure ? found.Error : await reports.ItemAsync(found.Value.Report, found.Value.Student.BranchId, ct);

        async Task<Result<(StudentSummary, ProgressReport)>> FindAsync() =>
            await access.OwnChildAsync(command.StudentId, ct) is not { } student ? IepErrors.StudentNotFound
            : await reports.FindAsync(command.StudentId, command.ReportId, ct) is { } report ? (student, report)
            : IepErrors.ReportNotFound;

        Task<bool> HasOpenedAsync(ProgressReport report) => db.ReportOpenings.AnyAsync(o => o.ReportId == report.Id && o.GuardianId == writes.UserId, ct);
    }
}

internal sealed class ListGuardianReportsHandler(IepAccess access, GuardianReportReads reports, ICurrentUser user)
    : IQueryHandler<ListGuardianReportsQuery, IReadOnlyList<GuardianReportSummary>>
{
    public async Task<Result<IReadOnlyList<GuardianReportSummary>>> HandleAsync(ListGuardianReportsQuery query, CancellationToken ct = default) =>
        await access.OwnChildAsync(query.StudentId, ct) is { } student
            ? Result.Success(await reports.ListAsync(student, user.UserId ?? Guid.Empty, ct))
            : IepErrors.StudentNotFound;
}

internal sealed class ListUnopenedReportsHandler(IepDbContext db, IStudentDirectory students, GuardianReportReads reports, ICurrentUser user)
    : IQueryHandler<ListUnopenedReportsQuery, IReadOnlyList<UnopenedReport>>
{
    public async Task<Result<IReadOnlyList<UnopenedReport>>> HandleAsync(ListUnopenedReportsQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        Guid[] children = [.. await students.GetChildrenAsync(me, ct)];
        var unopened = await reports.PublishedOf(children)
            .Where(r => !db.ReportOpenings.Any(o => o.ReportId == r.Id && o.GuardianId == me))
            .OrderBy(r => r.PublishedAt).ThenBy(r => r.Id)
            .Join(db.Ieps, r => r.IepId, i => i.Id, (r, i) => new { i.StudentId, r.Id, r.Kind, r.FirstDay, r.LastDay, IsUpdated = r.FollowsId != null }).ToListAsync(ct);
        return Result.Success<IReadOnlyList<UnopenedReport>>(
            unopened.ConvertAll(r => new UnopenedReport(r.StudentId, r.Id, r.Kind.ToString(), r.FirstDay, r.LastDay, r.IsUpdated)));
    }
}

/// <summary>What the guardians were told about a report is read once there is nothing more to open under it.</summary>
internal sealed class ReportToldWrites(IStudentDirectory students, INotificationMarks marks)
{
    /// <summary>Those that lead to one version of a report.</summary>
    private static readonly string[] AboutAVersion = [NotificationTemplateKeys.IepReportPublished, NotificationTemplateKeys.IepReportUpdated];

    public Task MarkReadAsync(Guid guardianId, Guid studentId, Guid reportId, DateTimeOffset at, CancellationToken ct) =>
        marks.MarkReadAsync(guardianId, AboutAVersion, IepMessageWrites.ReportLinkTo(studentId, reportId), [reportId], at, ct);

    /// <summary>For every guardian who sees the student.</summary>
    public async Task MarkReadByAllAsync(Guid studentId, IReadOnlyCollection<Guid> reportIds, DateTimeOffset at, CancellationToken ct)
    {
        foreach (Guid guardian in await students.GetGuardiansSeeingAsync(studentId, ct))
        {
            foreach (Guid report in reportIds)
            {
                await MarkReadAsync(guardian, studentId, report, at, ct);
            }
        }
    }
}

/// <summary>Tells every guardian who sees the student, also outside the app, each time that a report is published. Not who opened it by now, and nobody when
/// it was replaced or withdrawn by now.</summary>
internal sealed class ReportPublishedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages, ReportToldWrites told)
    : IIntegrationEventHandler<ProgressReportPublished>
{
    public async Task HandleAsync(ProgressReportPublished e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (e.ReplacedId is { } replaced)
        {
            await told.MarkReadByAllAsync(e.StudentId, [replaced], e.OccurredAtUtc, ct);
        }

        if (await db.ProgressReports.AnyAsync(r => r.Id == e.ReportId && r.Status == ReportStatus.Published, ct))
        {
            Guid[] opened = await db.ReportOpenings.Where(o => o.ReportId == e.ReportId).Select(o => o.GuardianId).ToArrayAsync(ct);
            await messages.OfReportAsync(
                e.StudentId, e.ReportId, e.ReplacedId is null ? NotificationTemplateKeys.IepReportPublished : NotificationTemplateKeys.IepReportUpdated, opened, ct);
        }
    }
}

/// <summary>Who opened the report does not have to open the message about it as well. It takes the lock, so the message is there already or is not sent any
/// more.</summary>
internal sealed class ReportOpenedHandler(IepWorkWrites work, ReportToldWrites told) : IIntegrationEventHandler<ProgressReportOpened>
{
    public async Task HandleAsync(ProgressReportOpened e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await told.MarkReadAsync(e.GuardianId, e.StudentId, e.ReportId, e.OccurredAtUtc, ct);
    }
}
