using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class ChangeSessionValidator : SessionRecordValidator<ChangeSessionCommand>
{
    public ChangeSessionValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

/// <summary>By the checks of recording. Who may change the IEP changes the session at once, and everybody else proposes it.</summary>
internal sealed class ChangeSessionHandler(IepDbContext db, SessionEditWrites edits, TimeProvider clock) : ICommandHandler<ChangeSessionCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(ChangeSessionCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, command.ExpectedVersion, s => s.ChangeRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Session session, ServiceOnIep on, StudentIepRights rights, _) = found.Value!;
        if (await db.SessionChanges.AnyAsync(c => c.SessionId == session.Id && c.Status == SessionChangeStatus.Waiting, ct))
        {
            return IepErrors.SessionChangeWaits;
        }

        Result<RecordEdit> edit = await edits.ReadAsync(found.Value!, command.Record!, ct);
        if (edit.IsFailure)
        {
            return edit.Error;
        }

        if (edit.Value!.Results.Count == 0 && edit.Value.Details == session.Details)
        {
            return IepErrors.SessionChangeIsNone;
        }

        var before = KeptRecord.Of(session, on.Iep.Objectives);
        KeptRecord after = before.With(edit.Value);
        if (after.MissingParts() is { Count: > 0 } missing)
        {
            return IepErrors.SessionMissing(missing);
        }

        DateTimeOffset now = clock.GetUtcNow();
        bool atOnce = rights.Right == IepRight.Change;
        var change = SessionChange.Of(
            session.Id, atOnce ? SessionChangeStatus.Applied : SessionChangeStatus.Waiting, before, after, command.Reason!.Trim(), edits.UserId, now);
        db.SessionChanges.Add(change);
        await edits.LogNameAsync(found.Value!, atOnce ? IepHistoryKind.SessionChangeApplied : IepHistoryKind.SessionChangeProposed, ct);
        if (atOnce)
        {
            session.Change(edit.Value);
            edits.SetRecorder(session);
            return await edits.SaveCompleteAsync(found.Value!, before.Results.Select(r => r.ObjectiveId), ct);
        }

        edits.Touch(session);
        edits.Tell(new SessionChangeProposed(Guid.CreateVersion7(), now, on.Iep.Id, on.Iep.StudentId, session.Id, change.Id, edits.UserId));
        return await edits.SaveAsync(found.Value!, ct);
    }
}

// ---- the decision

/// <summary>What accepting and rejecting share.</summary>
internal sealed class SessionChangeWrites(IepDbContext db, SessionEditWrites edits)
{
    /// <summary>A change that waits, with its session, for who may change the IEP.</summary>
    public async Task<Result<(SessionToChange Found, SessionChange Change)>> FindWaitingAsync(
        Guid sessionId, Guid changeId, uint? expectedVersion, CancellationToken ct)
    {
        Result<SessionToChange> found = await edits.FindToChangeAsync(sessionId, expectedVersion, _ => null, alsoEnded: false, ct);
        return found.IsFailure ? found.Error
            : await db.SessionChanges.SingleOrDefaultAsync(c => c.Id == changeId && c.SessionId == sessionId, ct) is not { } change
                ? IepErrors.SessionChangeNotFound
            : change.Status != SessionChangeStatus.Waiting ? IepErrors.SessionChangeNotWaiting
            : (found.Value!, change);
    }

    /// <summary>Tells who proposed it, and that nobody has to decide any more.</summary>
    public void TellDecided(SessionToChange found, SessionChange change, DateTimeOffset now) => edits.Tell(new SessionChangeDecided(
        Guid.CreateVersion7(), now, found.On.Iep.Id, found.On.Iep.StudentId, found.Session.Id, change.Id, edits.UserId));
}

/// <summary>Nothing else changed the session while the change waited. What is checked again is what can have changed beside it: an objective can be Mastered
/// or Stopped since.</summary>
internal sealed class AcceptSessionChangeHandler(SessionChangeWrites changes, SessionEditWrites edits, TimeProvider clock)
    : ICommandHandler<AcceptSessionChangeCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(AcceptSessionChangeCommand command, CancellationToken ct = default)
    {
        Result<(SessionToChange Found, SessionChange Change)> waiting =
            await changes.FindWaitingAsync(command.SessionId, command.ChangeId, command.ExpectedVersion, ct);
        if (waiting.IsFailure)
        {
            return waiting.Error;
        }

        (SessionToChange found, SessionChange change) = waiting.Value;
        RecordEdit edit = change.ReadAfter().EditOf(found.Session, found.On.Iep.Objectives);
        if (await edits.RefusalOfAsync(found, edit, ct) is { } refusal)
        {
            return refusal;
        }

        DateTimeOffset now = clock.GetUtcNow();
        found.Session.Change(edit);
        edits.SetRecorder(found.Session, change.MadeBy);
        change.Accept(edits.UserId, now);
        changes.TellDecided(found, change, now);
        await edits.LogNameAsync(found, IepHistoryKind.SessionChangeAccepted, ct);
        return await edits.SaveCompleteAsync(found, change.ReadBefore().Results.Select(r => r.ObjectiveId), ct);
    }
}

internal sealed class RejectSessionChangeValidator : AbstractValidator<RejectSessionChangeCommand>
{
    public RejectSessionChangeValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class RejectSessionChangeHandler(SessionChangeWrites changes, SessionEditWrites edits, TimeProvider clock)
    : ICommandHandler<RejectSessionChangeCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(RejectSessionChangeCommand command, CancellationToken ct = default)
    {
        Result<(SessionToChange Found, SessionChange Change)> waiting =
            await changes.FindWaitingAsync(command.SessionId, command.ChangeId, command.ExpectedVersion, ct);
        if (waiting.IsFailure)
        {
            return waiting.Error;
        }

        (SessionToChange found, SessionChange change) = waiting.Value;
        DateTimeOffset now = clock.GetUtcNow();
        string reason = command.Reason!.Trim();
        change.Reject(reason, edits.UserId, now);
        edits.Touch(found.Session);
        changes.TellDecided(found, change, now);
        await edits.LogAsync(found, IepHistoryKind.SessionChangeRejected, "reason", null, IepValue.Of(reason), ct);
        return await edits.SaveAsync(found, ct);
    }
}

// ---- what is told

/// <summary>Tells the Supervisors of the student's branch that a change waits. Not when it was decided by now.</summary>
internal sealed class SessionChangeProposedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<SessionChangeProposed>
{
    public async Task HandleAsync(SessionChangeProposed e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.SessionChanges.AnyAsync(c => c.Id == e.ChangeId && c.Status == SessionChangeStatus.Waiting, ct))
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepSessionChangeProposed, e.By, ct, subjectId: e.ChangeId,
                link: IepMessageWrites.SessionLinkTo(e.SessionId));
        }
    }
}

/// <summary>Marks what the Supervisors were told, and tells who proposed it what became of it, unless they decided it themselves or no longer work on the IEP.
/// They have nothing to do about it, so it is news.</summary>
internal sealed class SessionChangeDecidedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<SessionChangeDecided>
{
    public async Task HandleAsync(SessionChangeDecided e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkSessionChangeAsync(e.SessionId, ct);
        SessionChange change = await db.SessionChanges.AsNoTracking().SingleAsync(c => c.Id == e.ChangeId, ct);
        if (change.MadeBy == e.By)
        {
            return;
        }

        bool isAccepted = change.Status == SessionChangeStatus.Accepted;
        await messages.ToOneAsync(
            change.MadeBy, e.StudentId, e.IepId, null,
            isAccepted ? NotificationTemplateKeys.IepSessionChangeAccepted : NotificationTemplateKeys.IepSessionChangeRejected,
            isAccepted ? null : IepMessageWrites.ReasonOf(change.RejectReason), ct, IepMessageWrites.SessionLinkTo(e.SessionId));
    }
}
