using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Reports;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Reports;

/// <summary>Of two who make one at once, the second finds the Draft of the first. After a report from before a reopening comes the Final report of the new end,
/// as the system prepares it.</summary>
internal sealed class MakeReportVersionHandler(
    IepDbContext db, ReportWrites writes, ProgressReportReads reports, BranchDateReads dates, TimeProvider clock)
    : ICommandHandler<MakeReportVersionCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(MakeReportVersionCommand command, CancellationToken ct = default)
    {
        Result<ReportToChange> found = await writes.FindPublishedAsync(command.Id, null, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (ProgressReport report, StudentIepRights rights) = found.Value!;
        IndividualPlan iep = await db.Ieps.AsNoTracking().SingleAsync(i => i.Id == report.IepId, ct);
        if (report.NextVersionRefusal((await writes.DraftAfterAsync(report.Id, ct))?.Id, iep.Status) is { } refusal)
        {
            return refusal;
        }

        DateTimeOffset now = clock.GetUtcNow();
        ProgressReport next = report.IepReopenedAt is null ? report.NextVersion(writes.UserId, now) : await NextFinalAsync();
        db.ProgressReports.Add(next);
        writes.Log(next, IepHistoryKind.ReportNewVersion, now);
        await db.SaveChangesAsync(ct);
        return await reports.ItemAsync(next.Id, rights, ct);

        async Task<ProgressReport> NextFinalAsync()
        {
            DateOnly endedOn = (await dates.ClockAsync(rights.Student!, ct)).DateOf(iep.EndedAt)!.Value;
            return ProgressReport.Of(iep.Id, ReportKind.Final, null, new ReportPeriod(iep.StartDate!.Value, endedOn), writes.UserId, now, report);
        }
    }
}

internal sealed class WithdrawProgressReportValidator : AbstractValidator<WithdrawProgressReportCommand>
{
    public WithdrawProgressReportValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class WithdrawProgressReportHandler(
    IepDbContext db, ReportWrites writes, SystemReportWrites system, ProgressReportReads reports, TimeProvider clock)
    : ICommandHandler<WithdrawProgressReportCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(WithdrawProgressReportCommand command, CancellationToken ct = default)
    {
        Result<ReportToChange> found = await writes.FindPublishedAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (ProgressReport report, StudentIepRights rights) = found.Value!;
        (string reason, DateTimeOffset now) = (command.Reason!.Trim(), clock.GetUtcNow());
        report.Withdraw(reason, writes.UserId, now);
        writes.Log(report, IepHistoryKind.ReportWithdrawn, now, new IepChange("reason", null, IepValue.Of(reason)));
        if (await writes.DraftAfterAsync(report.Id, ct) is { } draft)
        {
            // After a reopening it is the Final report of the new end, and not an update of what is withdrawn.
            if (report.IepReopenedAt is null)
            {
                system.Discard(draft, ReportDiscardCode.ReportWithdrawn, now);
            }
            else
            {
                draft.StandAlone();
            }
        }

        db.Outbox().Enqueue(new ProgressReportWithdrawn(Guid.CreateVersion7(), now, report.Id, report.RootId, rights.Student!.Id, writes.UserId));
        await db.SaveChangesAsync(ct);
        return await reports.ItemAsync(report.Id, rights, ct);
    }
}

/// <summary>Tells every guardian who sees the student, in the app only. What they were told of any version of it is read: it leads nowhere.</summary>
internal sealed class ReportWithdrawnNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages, ReportToldWrites told)
    : IIntegrationEventHandler<ProgressReportWithdrawn>
{
    public async Task HandleAsync(ProgressReportWithdrawn e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        Guid[] versions = await db.ProgressReports.Where(r => r.RootId == e.RootId && r.PublishedAt != null).Select(r => r.Id).ToArrayAsync(ct);
        await told.MarkReadByAllAsync(e.StudentId, versions, e.OccurredAtUtc, ct);
        await messages.OfWithdrawnReportAsync(e.StudentId, e.ReportId, ct);
    }
}
