using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

internal sealed class MarkSessionNotHeldValidator : AbstractValidator<MarkSessionNotHeldCommand>
{
    /// <summary>What a person can say. That the IEP ended is for the system.</summary>
    private static readonly string[] Reasons = [.. Enum.GetNames<NotHeldReason>().Except([nameof(NotHeldReason.IepEnded)])];

    public MarkSessionNotHeldValidator()
    {
        RuleFor(c => c.Reason).NotEmpty();
        RuleFor(c => c.Reason).Must(r => Reasons.Contains(r)).WithErrorCode(ValidationErrorCodes.Invalid).When(c => !string.IsNullOrEmpty(c.Reason));
        RuleFor(c => c.Text).NotEmpty().MaximumLength(Written.NoteMaxLength).When(c => c.Reason == nameof(NotHeldReason.Other));
        RuleFor(c => c.Text).Must(t => Written.OrNull(t) is null).WithErrorCode(ValidationErrorCodes.Invalid)
            .WithMessage("Only the reason Other takes a text.").When(c => c.Reason != nameof(NotHeldReason.Other));
    }
}

internal sealed class MarkSessionNotHeldHandler(
    SessionEditWrites edits, SessionGroupWrites groups, ClassScheduleWrites schedules, BranchDateReads dates, TimeProvider clock)
    : ICommandHandler<MarkSessionNotHeldCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(MarkSessionNotHeldCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, command.ExpectedVersion, s => s.NotHeldRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        string? text = Written.OrNull(command.Text);
        Session session = found.Value!.Session;
        session.MarkNotHeld(
            Enum.Parse<NotHeldReason>(command.Reason!), text, edits.UserId, clock.GetUtcNow(), await dates.TodayAsync(found.Value.Rights.Student!, ct));
        await groups.FollowHeldAsync(session, ct);

        // Setting it back takes both off the session, so the history keeps them.
        List<IepChange> why = [new IepChange("notHeldReason", null, IepValue.Of(command.Reason))];
        if (text is not null)
        {
            why.Add(new IepChange("reason", null, IepValue.Of(text)));
        }

        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionNotHeld, SessionStatus.Planned, ct, why);
        await schedules.TellOfOutcomeAsync(SessionToSchedule.Of(found.Value), ct);
        return await edits.SaveAsync(found.Value, ct);
    }
}

/// <summary>It does not bring the service to its total, as little as undoing a start. Its group is as it was before.</summary>
internal sealed class SetSessionBackHandler(SessionBackWrites back, SessionEditWrites edits, ClassScheduleWrites schedules, SessionGroupWrites groups)
    : ICommandHandler<SetSessionBackCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(SetSessionBackCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await back.FindAsync(command.SessionId, command.ExpectedVersion, s => s.SetBackRefusal, ct, returnsToGroup: true);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var set = SessionToSchedule.Of(found.Value!);
        if (!await back.PlanAgainAsync(found.Value!, (session, service, today) => session.SetBack(service, today), ct))
        {
            await schedules.TellOfOutcomeAsync(set, ct);
        }

        await edits.LogStatusAsync(found.Value!, IepHistoryKind.SessionSetBack, SessionStatus.NotHeld, ct);

        // With who holds it now, and without a Room of another branch.
        await schedules.ReturnToGroupAsync(set, ct);
        await groups.FollowHeldAsync(set.Session, ct);
        return await edits.SaveAsync(found.Value!, ct);
    }
}

/// <summary>A session that is Planned again, set back or with its start undone. When its service got another provider meanwhile it goes to them now, by the same
/// rules as the other sessions did then.</summary>
internal sealed class SessionBackWrites(
    SessionEditWrites edits, SessionRecordReads records, ClassScheduleWrites schedules, SessionGroupWrites groups, HolderChangeWrites holders,
    OpenSessionWrites openSessions, BranchDateReads dates)
{
    /// <summary>For who may record it. The lock of the branch comes before that of the student, who can move until both are taken.</summary>
    /// <param name="returnsToGroup">It can come back into its group, so the students of that are locked too.</param>
    public async Task<Result<SessionToChange>> FindAsync(
        Guid sessionId, uint? expectedVersion, Func<Session, Error?> statusRefusal, CancellationToken ct, bool returnsToGroup = false)
    {
        Guid? branchId = await schedules.LockBranchOfAsync(await records.IepOfAsync(sessionId, ct), ct);
        if (returnsToGroup)
        {
            await schedules.LockStudentsAsync(await groups.WithFormerOthersAsync(sessionId, ct), ct);
        }

        Result<SessionToChange> found = await edits.FindToRecordAsync(sessionId, expectedVersion, statusRefusal, ct);
        return found.IsSuccess && found.Value!.Rights.Student!.BranchId != branchId ? ConcurrencyErrors.Conflict : found;
    }

    /// <param name="step">Makes it Planned. Takes its service and the day it is in the branch.</param>
    /// <returns>Whether somebody else holds it now.</returns>
    public async Task<bool> PlanAgainAsync(SessionToChange found, Action<Session, SessionService, DateOnly> step, CancellationToken ct)
    {
        (Session session, SessionService service, StudentSummary student) = (found.Session, found.On.Service, found.Rights.Student!);
        Guid heldBefore = session.HolderId;
        step(session, service, await dates.TodayAsync(student, ct));

        // Before the week logs it: the student can have come from another branch meanwhile.
        await openSessions.LeaveRoomElsewhereAsync(session, student.BranchId, ct);
        await holders.FollowAsync(student, service, [(session, heldBefore)], ct);
        return session.HolderId != heldBefore;
    }
}
