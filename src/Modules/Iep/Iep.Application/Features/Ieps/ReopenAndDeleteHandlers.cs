using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Application.Features.Reports;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

// ---- reopening

internal sealed class ReopenIepValidator : AbstractValidator<ReopenIepCommand>
{
    public ReopenIepValidator()
    {
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
        RuleFor(c => c.EndDate).NotNull();
    }
}

/// <summary>Undoes an end that came too early. The IEP passed the checks of an activation once, and they are no rule for later, so they are not asked
/// again.</summary>
internal sealed class ReopenIepHandler(
    IepDbContext db, IepEditWrites edits, IepStepReads steps, SessionEndWrites endedSessions, OpenSessionWrites openSessions, SessionWrites sessions,
    ProgressWrites progress, SystemReportWrites reports, SessionFileNewsWrites fileNews, BranchDateReads dates, TimeProvider clock) : ICommandHandler<ReopenIepCommand, IepItem>
{
    private static readonly ValidationError EndsInThePast =
        new([new FieldError("endDate", ValidationErrorCodes.Range, "The end date is not before today.")]);

    public async Task<Result<IepItem>> HandleAsync(ReopenIepCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAlsoEndedAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        if (IepStepReads.RefusalToReopen(iep, found.Value.Rights.Student!, await steps.AllOfAsync(iep.StudentId, ct)) is { } refusal)
        {
            return refusal;
        }

        DateTimeOffset now = clock.GetUtcNow();
        TimeZoneInfo zone = await dates.ZoneAsync(found.Value.Rights.Student!.BranchId, ct);
        (DateOnly today, DateOnly start, DateOnly end) = (BranchDateReads.DateIn(zone, now), iep.StartDate!.Value, command.EndDate!.Value);
        if (end < today || end < start)
        {
            return EndsInThePast;
        }

        (string endedHow, DateOnly endedOn) = (iep.EndedHow!.Value.ToString(), BranchDateReads.DateIn(zone, iep.EndedAt!.Value));
        (DateOnly endBefore, bool wasVisible) = (iep.EndDate!.Value, iep.IsVisibleToGuardians);
        IReadOnlyList<IepChange> changes = iep.Reopen(end, command.Reason!.Trim(), endedOn, now);

        // First they are there again, without a Room of a branch that their student left meanwhile. Then they obey the total that the new end date gives. A refusal takes
        // it all back.
        await endedSessions.ReopenAsync(iep.Id, ct);
        await openSessions.LeaveRoomsElsewhereAsync(found.Value.Rights.Student!, ct);
        Result<IReadOnlyList<IepChange>> followed = await sessions.FollowAllAsync(found.Value, ct);
        if (followed.IsFailure)
        {
            return followed.Error;
        }

        // The staff were told of an end that did not hold, so they are told again, also of the same date.
        db.EndNotices.RemoveRange(await db.EndNotices.Where(n => n.IepId == iep.Id).ToListAsync(ct));
        await progress.TellAgainAsync(iep, ct);
        await reports.FollowReopeningAsync(iep.Id, command.Reason!.Trim(), now, ct);

        Guid[] running = await db.SessionServices.Where(s => s.IepId == iep.Id && (s.EndDate == null || s.EndDate > today)).Select(s => s.Id).ToArrayAsync(ct);
        edits.Tell(new IepReopened(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, endedHow, endedOn, start, end, running, edits.UserId));
        TellGuardians(iep, wasVisible, end != endBefore, now);
        await fileNews.OfIepAsync(iep, edits.UserId, ct);

        // The view of the teachers was empty since the end.
        if (await db.Accommodations.AnyAsync(a => a.IepId == iep.Id && a.AddedAt != null, ct))
        {
            edits.Tell(new IepAccommodationsChanged(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, edits.UserId, IsActive: true));
        }

        return await edits.SaveAsync(found.Value, IepHistoryKind.Reopened, [.. changes, .. followed.Value!], now, ct);
    }

    /// <summary>A Cancelled one was hidden from them, unless a Supervisor had shown it. Else what is new to them is the last day of the
    /// services.</summary>
    private void TellGuardians(IndividualPlan iep, bool wasVisible, bool isEndMoved, DateTimeOffset now)
    {
        if (!wasVisible && iep.IsVisibleToGuardians)
        {
            edits.Tell(new IepShownToGuardian(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, edits.UserId));
        }
        else if (isEndMoved && iep.PartsSeenByGuardians.Contains(GuardianPart.Services))
        {
            edits.Tell(new IepVisiblePartsChanged(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, [GuardianPart.Services], edits.UserId));
        }
    }
}

// ---- deleting

internal sealed class DeleteDraftIepValidator : AbstractValidator<DeleteDraftIepCommand>
{
    public DeleteDraftIepValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

/// <summary>A Draft was never Active: no status leads back to it. So the status alone says whether an IEP can be deleted.</summary>
internal sealed class DeleteDraftIepHandler(IepDbContext db, IepEditWrites edits, IepStepReads steps, TimeProvider clock) : ICommandHandler<DeleteDraftIepCommand>
{
    public async Task<Result> HandleAsync(DeleteDraftIepCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct, IepErrors.DeleteDraftOnly);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        if (await steps.WhatKeepsAsync(iep.Id, ct) is { Count: > 0 } keeps)
        {
            return IepErrors.DraftKept(keeps);
        }

        DateTimeOffset now = clock.GetUtcNow();
        Guid[] printedBy = await db.Printings.Where(p => p.IepId == iep.Id).Select(p => p.PrintedBy).Distinct().ToArrayAsync(ct);
        await RemoveAsync(iep, ct);
        db.Deletions.Add(IepDeletion.Of(iep, command.Reason!.Trim(), printedBy, edits.UserId, now));
        edits.Tell(new IepDraftDeleted(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, edits.UserId));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>With every part that is audited, so that each has its row in the audit log, and what is within another part first. The database takes
    /// the history, the reminders and the notices along.</summary>
    /// <param name="iep">With its parts and its objectives.</param>
    private async Task RemoveAsync(IndividualPlan iep, CancellationToken ct)
    {
        db.RemoveRange(await db.SessionServices.Where(s => s.IepId == iep.Id).ToListAsync(ct));
        db.RemoveRange(await db.SupportServices.Where(s => s.IepId == iep.Id).ToListAsync(ct));
        db.RemoveRange(await db.Accommodations.Include(a => a.Subjects).Where(a => a.IepId == iep.Id).ToListAsync(ct));
        db.RemoveRange(await db.Suggestions.Where(s => s.IepId == iep.Id).ToListAsync(ct));
        db.RemoveRange(await db.MedicalSupport.Where(m => m.IepId == iep.Id).ToListAsync(ct));
        db.RemoveRange(await db.TeamMeetings.Where(m => m.IepId == iep.Id).ToListAsync(ct));
        db.RemoveRange(iep.Points.ToArray());
        db.RemoveRange(iep.FamilyPractices.ToArray());
        db.RemoveRange(iep.Behaviours.ToArray());
        db.RemoveRange(await db.ObjectiveSources.Where(s => s.IepId == iep.Id).ToListAsync(ct));
        db.RemoveRange(iep.Objectives.ToArray());
        db.RemoveRange(iep.Goals.ToArray());
        db.Remove(iep);
        await db.Printings.Where(p => p.IepId == iep.Id).ExecuteDeleteAsync(ct);
    }
}

/// <summary>What was told about the Draft leads nowhere any more, and nobody has anything to do on it.</summary>
internal sealed class IepDraftDeletedHandler(IepWorkWrites work, INotificationMarks marks) : IIntegrationEventHandler<IepDraftDeleted>
{
    public async Task HandleAsync(IepDraftDeleted e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await marks.MarkGoneAsync(IepMessageWrites.LinkTo(e.IepId), ct);
    }
}
