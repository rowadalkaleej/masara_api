using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts.EducationalDiagnoses;
using FluentValidation;
using Iep.Application.Features.Reports;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>What stands before the end of an IEP: where it is in time, and what nobody has finished.</summary>
internal sealed class IepEndReads(IepDbContext db, CareTeamReads careTeams, WaitingChangeReads waitingChanges, BranchDateReads dates)
{
    /// <summary>Null when there is nothing to say: it is not Active, or its notice period has not begun.</summary>
    /// <param name="iep">With its objectives and its parts.</param>
    public async Task<IepEnding?> EndingAsync(IndividualPlan iep, StudentSummary student, CancellationToken ct)
    {
        DateOnly today = await dates.TodayAsync(student, ct);
        return iep.PeriodOn(today) is not { } period ? null
            : new IepEnding(
                period.ToString(), period == EndPeriod.Notice ? iep.DaysLeft(today) : null, iep.EndDate!.Value.AddDays(iep.GraceDays + 1),
                [.. await WaitingAsync(iep, ct), .. await UnfinishedAsync(iep, student, ct)]);
    }

    /// <summary>What waits for the decision of a Supervisor, the longest first.</summary>
    /// <param name="iep">With its objectives.</param>
    public async Task<IReadOnlyList<IepUnfinished>> WaitingAsync(IndividualPlan iep, CancellationToken ct)
    {
        Guid[] suggested = await db.Suggestions.Where(s => s.IepId == iep.Id && s.Status == SuggestionStatus.Waiting)
            .OrderBy(s => s.SuggestedAt).ThenBy(s => s.Id).Select(s => s.Id).ToArrayAsync(ct);
        var services = await db.SupportServices.Where(s => s.IepId == iep.Id && s.AddedAt == null)
            .Select(s => new { s.SuggestionId, s.ServiceNameAr, s.ServiceNameEn }).ToListAsync(ct);
        var accommodations = await db.Accommodations.Where(a => a.IepId == iep.Id && a.AddedAt == null)
            .Select(a => new { a.SuggestionId, a.AccommodationNameAr, a.AccommodationNameEn }).ToListAsync(ct);
        var names = services.Select(s => (s.SuggestionId, Kind: "SupportServiceSuggestion", Name: new IepText(s.ServiceNameAr, s.ServiceNameEn)))
            .Concat(accommodations.Select(a => (a.SuggestionId, Kind: "AccommodationSuggestion", Name: new IepText(a.AccommodationNameAr, a.AccommodationNameEn))))
            .ToDictionary(n => n.SuggestionId!.Value);
        return
        [
            .. iep.Objectives.Where(o => o.OwnText == OwnTextState.Waiting).OrderBy(o => o.SentAt).ThenBy(o => o.Id)
                .Select(o => new IepUnfinished("PendingObjective", o.Id, NameOf(o), null)),
            .. suggested.Select(id => new IepUnfinished(names[id].Kind, id, names[id].Name, null)),
            .. (await waitingChanges.OfAsync(iep.Id, ct))
                .Select(c => new IepUnfinished(
                    c.IsOfFile ? "SessionFileRemoval" : "SessionChange", c.Id, new IepText(c.Service.NameAr, c.Service.NameEn), null, c.SessionId, c.Number)),
        ];
    }

    /// <summary>The Draft and Incomplete sessions, the Drafts first. Of a Draft it says nothing but that it is one.</summary>
    public async Task<IReadOnlyList<IepUnfinished>> UnfinishedSessionsAsync(Guid iepId, CancellationToken ct) =>
    [
        .. (await (
            from s in db.Sessions.Where(Session.InWork)
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            where v.IepId == iepId
            orderby s.Status != SessionStatus.Draft, v.ServiceNameEn, v.Id, s.Number
            select new { s.Id, s.Status, s.Number, v.ServiceNameAr, v.ServiceNameEn }).ToListAsync(ct))
        .Select(s => new IepUnfinished(
            s.Status == SessionStatus.Draft ? "DraftSession" : "IncompleteSession", s.Id, new IepText(s.ServiceNameAr, s.ServiceNameEn), null, s.Id, s.Number)),
    ];

    /// <summary>What else nobody has finished.</summary>
    /// <param name="iep">With its objectives and its parts.</param>
    public async Task<IReadOnlyList<IepUnfinished>> UnfinishedAsync(IndividualPlan iep, StudentSummary student, CancellationToken ct)
    {
        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(student, ct);
        return
        [
            .. iep.Objectives.Where(o => !o.IsPending && !o.IsReadOnly && !(o.ResponsibleId is { } responsible && careTeam.Contains(responsible)))
                .OrderBy(o => o.Priority ?? int.MaxValue).ThenBy(o => o.Id).Select(o => new IepUnfinished("ObjectiveWithoutResponsible", o.Id, NameOf(o), null)),
            .. Enum.GetValues<IepSection>().Where(iep.IsUnfilled).Select(s => new IepUnfinished("EmptySection", null, null, s.ToString())),
            .. await UnfinishedSessionsAsync(iep.Id, ct),
        ];
    }

    private static IepText NameOf(IepObjective o) => new(o.PerformanceAr, o.PerformanceEn);
}

/// <summary>The end of an IEP, in whatever way it comes. Whoever ends one has taken the lock of its student's IEPs.</summary>
internal sealed class IepEndWrites(
    IepDbContext db, IepHistoryWrites history, SessionEndWrites sessions, SystemReportWrites reports, BranchDateReads dates)
{
    /// <summary>Saves it. What still waits for a Supervisor is rejected by the system: nobody can decide on it any more. One that
    /// is Completed gets a Draft of its Final report.</summary>
    /// <param name="iep">With its objectives.</param>
    /// <param name="reason">Only of a cancel.</param>
    /// <param name="by">Null when it ends by itself.</param>
    public async Task EndAsync(IndividualPlan iep, StudentSummary student, IepEndKind how, string? reason, Guid? by, DateTimeOffset now, CancellationToken ct)
    {
        foreach (IepObjective waiting in iep.Objectives.Where(o => o.OwnText == OwnTextState.Waiting))
        {
            db.History.Add(IepHistoryEntry.Of(iep.Id, IepHistoryKind.PendingObjectiveRejected, waiting.RejectAsEnded(now), null, now));
            db.Outbox().Enqueue(new PendingObjectiveRejected(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, waiting.Id, null));
        }

        foreach (IepSuggestion waiting in await db.Suggestions.Where(s => s.IepId == iep.Id && s.Status == SuggestionStatus.Waiting).ToListAsync(ct))
        {
            waiting.RejectAsEnded(now);
        }

        // One number for all of them: there can be thousands.
        int notHeld = await sessions.EndAsync(iep, student.BranchId, now, ct);
        IReadOnlyList<IepChange> changes =
        [
            .. iep.End(how, reason, by, now),
            .. notHeld == 0 ? Array.Empty<IepChange>() : [new IepChange("sessionsNotHeld", null, IepValue.Of((decimal?)notHeld))],
        ];
        IepHistoryKind kind = how == IepEndKind.Cancelled ? IepHistoryKind.Cancelled : IepHistoryKind.Completed;
        if (how == IepEndKind.NextActivated)
        {
            // The care team is told once for the one act, of the next IEP.
            db.History.Add(IepHistoryEntry.Of(iep.Id, kind, changes, by, now));
        }
        else
        {
            history.Record(iep, kind, changes, by, now);
        }

        DateOnly endedOn = BranchDateReads.DateIn(await dates.ZoneAsync(student.BranchId, ct), now);
        db.Outbox().Enqueue(new IepEnded(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, how.ToString(), iep.StartDate, endedOn, by));
        if (how != IepEndKind.Cancelled)
        {
            await reports.PrepareFinalAsync(iep, endedOn, now, ct);
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>What the last approved diagnosis of a student allows: a re-diagnosis, or a new Draft once an IEP ended.</summary>
internal sealed class NextStepReads(IApprovedDiagnosisDirectory diagnoses)
{
    /// <summary>As Diagnosis decides it, for a Supervisor of the student.</summary>
    public async Task<bool> CanStartReDiagnosisAsync(StudentSummary student, CancellationToken ct) =>
        student.IsApplicantOrEnrolled && await LatestAsync(student, ct) is { IsAnotherOpen: false };

    /// <summary>The last approved diagnosis when it does not say Eligible; null when it does.</summary>
    public async Task<LatestDiagnosis?> NoLongerEligibleAsync(StudentSummary student, CancellationToken ct) =>
        await LatestAsync(student, ct) is { Outcome: not DraftIepWrites.Eligible } latest ? latest : null;

    /// <summary>The diagnosis that a new Draft is made from, or why none is made.</summary>
    /// <param name="ieps">All of the student.</param>
    public async Task<Result<Guid>> DiagnosisForDraftAsync(StudentSummary student, IReadOnlyCollection<IndividualPlan> ieps, CancellationToken ct)
    {
        if (ieps.SingleOrDefault(i => i.Status == IepStatus.Draft) is { } draft)
        {
            return IepErrors.DraftExists(draft.Id);
        }

        if (!student.IsApplicantOrEnrolled)
        {
            return IepErrors.StudentLeft;
        }

        return await LatestAsync(student, ct) is not { Outcome: DraftIepWrites.Eligible } latest ? IepErrors.NoEligibleDiagnosis
            : ieps.Any(i => i.EducationalDiagnosisId == latest.Id && i.Status != IepStatus.Cancelled) ? IepErrors.DiagnosisInUse
            : latest.Id;
    }

    private async Task<LatestDiagnosis?> LatestAsync(StudentSummary student, CancellationToken ct) =>
        (await diagnoses.GetLatestAsync([student.Id], ct)).SingleOrDefault();
}

internal sealed class ChangeIepEndDateValidator : AbstractValidator<ChangeIepEndDateCommand>
{
    public ChangeIepEndDateValidator() => RuleFor(c => c.EndDate).NotNull();
}

/// <summary>Only an earlier day has to be confirmed. The sessions that have a day after it then need rescheduling.</summary>
internal sealed class ChangeIepEndDateHandler(IepDbContext db, IepEditWrites edits, SessionWrites sessions, BranchDateReads dates, TimeProvider clock)
    : ICommandHandler<ChangeIepEndDateCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeIepEndDateCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        if (iep.Status != IepStatus.Active)
        {
            return IepErrors.EndDateOnActiveOnly;
        }

        (DateOnly before, DateOnly next) = (iep.EndDate!.Value, command.EndDate!.Value);
        if (next != before
            && await RefusalAsync(iep, next, await dates.TodayAsync(found.Value.Rights.Student!, ct), command.ConfirmedSessions, ct) is { } refused)
        {
            return refused;
        }

        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyList<IepChange> changes = iep.ChangeEndDate(next, now);
        if (changes.Count == 0)
        {
            return await edits.ItemAsync(found.Value, ct);
        }

        // The staff can have been told of this date before it was moved, so they are told again.
        db.EndNotices.RemoveRange(await db.EndNotices.Where(n => n.IepId == iep.Id && n.EndDate == next).ToListAsync(ct));
        Result<IReadOnlyList<IepChange>> followed = await sessions.FollowAllAsync(found.Value, ct);
        if (followed.IsFailure)
        {
            return followed.Error;
        }

        edits.Tell(new IepEndDateChanged(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, before, next, edits.UserId));
        return await edits.SaveAsync(found.Value, IepHistoryKind.EndDateChanged, [.. changes, .. followed.Value!], now, ct);
    }

    /// <summary>Why it does not move there; null when it does.</summary>
    /// <param name="next">Another day than it has.</param>
    private async Task<Error?> RefusalAsync(IndividualPlan iep, DateOnly next, DateOnly today, int? confirmed, CancellationToken ct)
    {
        if (next > iep.EndDate)
        {
            return next < today ? IepErrors.EndDateTooEarly(today) : null;
        }

        IQueryable<Session> sessionsOfIep = db.Sessions.OfIep(db, iep.Id);
        DateOnly? recorded = await sessionsOfIep.Where(s => s.Status != SessionStatus.Planned).MaxAsync(s => s.HeldDate ?? s.PlannedDate, ct);
        DateOnly earliest = recorded > today ? recorded.Value : today;
        if (next < earliest)
        {
            return IepErrors.EndDateTooEarly(earliest);
        }

        (DateOnly? last, DateOnly? nextLast) = (iep.LastSessionDay, IndividualPlan.LastSessionDayOf(next, iep.GraceDays));
        int waiting = await sessionsOfIep.CountAsync(s => s.Status == SessionStatus.Planned && s.PlannedDate > nextLast && s.PlannedDate <= last, ct);
        return confirmed == waiting ? null : IepErrors.EndDateMovesEarlier(waiting);
    }
}

/// <summary>Of two who end an IEP at once, or who end it and activate it, the second finds what the first did.</summary>
internal sealed class CompleteIepHandler(IepEditWrites edits, IepEndReads ending, IepEndWrites ends, TimeProvider clock)
    : ICommandHandler<CompleteIepCommand, IepCompletion>
{
    public async Task<Result<IepCompletion>> HandleAsync(CompleteIepCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        if (iep.Status != IepStatus.Active)
        {
            return IepErrors.CompleteOnActiveOnly;
        }

        IReadOnlyList<IepUnfinished> waiting = await ending.WaitingAsync(iep, ct);
        if (waiting.Count > 0)
        {
            return IepErrors.CompletionWaiting(waiting);
        }

        if (!command.EndAnyway && await ending.UnfinishedSessionsAsync(iep.Id, ct) is { Count: > 0 } unfinished)
        {
            return IepErrors.CompletionUnfinished(unfinished);
        }

        await ends.EndAsync(iep, found.Value.Rights.Student!, IepEndKind.ByHand, null, edits.UserId, clock.GetUtcNow(), ct);
        IepItem ended = await edits.ItemAsync(found.Value, ct);
        return new IepCompletion(ended, ended.CanStartReDiagnosis);
    }
}

internal sealed class CancelIepValidator : AbstractValidator<CancelIepCommand>
{
    public CancelIepValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class CancelIepHandler(IepEditWrites edits, IepEndWrites ends, TimeProvider clock) : ICommandHandler<CancelIepCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(CancelIepCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        await ends.EndAsync(
            found.Value!.Iep, found.Value.Rights.Student!, IepEndKind.Cancelled, command.Reason!.Trim(), edits.UserId, clock.GetUtcNow(), ct);
        return await edits.ItemAsync(found.Value, ct);
    }
}

/// <summary>For a Supervisor, after a Draft was cancelled or deleted. The rest is as when a diagnosis is approved.</summary>
internal sealed class MakeDraftIepHandler(
    IepDbContext db, IepAccess access, IepReads ieps, IepStepReads steps, NextStepReads next, DraftIepWrites drafts, IepEditWrites edits, TimeProvider clock)
    : ICommandHandler<MakeDraftIepCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(MakeDraftIepCommand command, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.LockStudentAsync(command.StudentId, ct);
        if (rights.Right != IepRight.Change)
        {
            return rights.Right == IepRight.None ? IepErrors.StudentNotFound : IepErrors.IepSupervisorOnly;
        }

        Result<Guid> diagnosis = await next.DiagnosisForDraftAsync(rights.Student!, await steps.AllOfAsync(command.StudentId, ct), ct);
        if (diagnosis.IsFailure)
        {
            return diagnosis.Error;
        }

        Guid made = await drafts.AddAsync(diagnosis.Value, edits.UserId, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return await ieps.ItemAsync(made, rights, ct);
    }
}
