using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Iep.Application.Features.Ieps;
using Iep.Contracts;
using Iep.Contracts.Ieps;
using Iep.Contracts.Reports;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Reports;

/// <summary>A Draft of a report that the caller may change.</summary>
/// <param name="Report">With its comments and notes.</param>
internal sealed record ReportToChange(ProgressReport Report, StudentIepRights Rights);

/// <summary>The way of every change of a report: who may do it, that it is a Draft, and its line in the history of the IEP. It is no edit of the IEP, so nobody is
/// told and the version of the IEP does not move.</summary>
internal sealed class ReportWrites(
    IepDbContext db, IepAccess access, ProgressReportReads reports, ReportContentReads contents, ICurrentUser user, TimeProvider clock)
{
    public Guid UserId => user.UserId ?? Guid.Empty;

    /// <summary>The Draft for a Supervisor.</summary>
    public Task<Result<ReportToChange>> FindForSupervisorAsync(Guid id, uint? expectedVersion, CancellationToken ct) =>
        FindForSupervisorAsync(id, r => RefusalOf(r, expectedVersion), ct);

    /// <summary>The published one for a Supervisor. It is the last of its versions: only a Draft can follow it.</summary>
    public Task<Result<ReportToChange>> FindPublishedAsync(Guid id, uint? expectedVersion, CancellationToken ct) => FindForSupervisorAsync(
        id, r => r.Status != ReportStatus.Published ? IepErrors.ReportNotLatestPublished : ConflictOf(r, expectedVersion), ct);

    private async Task<Result<ReportToChange>> FindForSupervisorAsync(Guid id, Func<ProgressReport, Error?> refusalOf, CancellationToken ct)
    {
        Result<ReportToChange> read = await ReadAsync(id, r => r.Right == IepRight.Change, ct);
        return read.IsFailure ? read.Error : refusalOf(read.Value!.Report) is { } refusal ? refusal : read;
    }

    /// <summary>The Draft of the next version of this report, if there is one.</summary>
    public Task<ProgressReport?> DraftAfterAsync(Guid id, CancellationToken ct) =>
        db.ProgressReports.SingleOrDefaultAsync(r => r.FollowsId == id && r.Status == ReportStatus.Draft, ct);

    /// <summary>The report with one of its objectives, for a Supervisor who comments on it.</summary>
    public Task<Result<(ReportToChange Found, IepObjective Objective)>> FindToCommentAsync(
        Guid id, Guid objectiveId, uint? expectedVersion, CancellationToken ct) =>
        FindObjectiveAsync(id, objectiveId, expectedVersion, r => r.Right == IepRight.Change, _ => true, ct);

    /// <summary>The same for who writes the internal note.</summary>
    public Task<Result<(ReportToChange Found, IepObjective Objective)>> FindToNoteAsync(Guid id, Guid objectiveId, uint? expectedVersion, CancellationToken ct) =>
        FindObjectiveAsync(id, objectiveId, expectedVersion, r => r.MayReadDraftReports, found => found.Found.Rights.MayNoteOn(found.Objective), ct);

    /// <summary>Who may not write is told that before anything about the state or the version of the report.</summary>
    private async Task<Result<(ReportToChange Found, IepObjective Objective)>> FindObjectiveAsync(
        Guid id, Guid objectiveId, uint? expectedVersion, Func<StudentIepRights, bool> may, Func<(ReportToChange Found, IepObjective Objective), bool> mayOnIt,
        CancellationToken ct)
    {
        Result<ReportToChange> read = await ReadAsync(id, may, ct);
        if (read.IsFailure)
        {
            return read.Error;
        }

        (ProgressReport report, StudentIepRights rights) = read.Value!;
        if (await db.Objectives.AsNoTracking().SingleOrDefaultAsync(o => o.Id == objectiveId && o.IepId == report.IepId, ct) is not { } objective)
        {
            return IepErrors.ObjectiveNotFound;
        }

        (ReportToChange Found, IepObjective Objective) found = (read.Value!, objective);
        return !mayOnIt(found) ? IepErrors.ReportNoteNotYours
            : !(await contents.ObjectivesAsync(report, rights.Student!, ct)).Any(o => o.ObjectiveId == objectiveId) ? IepErrors.ObjectiveNotFound
            : RefusalOf(report, expectedVersion) is { } refusal ? refusal
            : found;
    }

    /// <summary>It is read after the lock of the student's IEPs, and so is what the caller may do. The student can have been erased meanwhile.</summary>
    /// <param name="may">What somebody who reads it needs to be allowed.</param>
    private async Task<Result<ReportToChange>> ReadAsync(Guid id, Func<StudentIepRights, bool> may, CancellationToken ct)
    {
        if (await db.ProgressReports.Where(r => r.Id == id).Select(r => (Guid?)r.IepId).SingleOrDefaultAsync(ct) is not { } iepId)
        {
            return IepErrors.ReportNotFound;
        }

        StudentIepRights rights = await access.LockIepAsync(iepId, ct);
        return await db.ProgressReports.Include(r => r.Comments).Include(r => r.Notes).AsSplitQuery().SingleOrDefaultAsync(r => r.Id == id, ct) is not { } report
            || !rights.MayReadReport(report.Status) ? IepErrors.ReportNotFound
            : !may(rights) ? IepErrors.IepSupervisorOnly
            : new ReportToChange(report, rights);
    }

    private static Error? RefusalOf(ProgressReport report, uint? expectedVersion) =>
        report.Status != ReportStatus.Draft ? IepErrors.ReportDraftOnly : ConflictOf(report, expectedVersion);

    private static Error? ConflictOf(ProgressReport report, uint? expectedVersion) =>
        expectedVersion is { } expected && expected != report.Version ? ConcurrencyErrors.Conflict : null;

    /// <summary>A line in the history of the IEP. It names the report by its period.</summary>
    public void Log(ProgressReport report, IepHistoryKind kind, DateTimeOffset now, params IepChange[] changes) =>
        db.History.Add(LineOf(report, kind, UserId, now, changes));

    /// <param name="by">Null when the system did it.</param>
    public static IepHistoryEntry LineOf(ProgressReport report, IepHistoryKind kind, Guid? by, DateTimeOffset now, params IepChange[] changes) =>
        IepHistoryEntry.Of(report.IepId, kind, [new IepChange("reportPeriod", null, IepValue.Of(PeriodOf(report))), .. changes], by, now);

    /// <summary>Saves a text, unless it is as it was.</summary>
    /// <param name="objective">Null for the overall comment.</param>
    /// <param name="write">Given the moment.</param>
    public async Task<ProgressReportItem> SaveTextAsync(
        ReportToChange found, IepHistoryKind kind, IepObjective? objective, string? before, string? after, Action<DateTimeOffset> write, CancellationToken ct)
    {
        if (before != after)
        {
            DateTimeOffset now = clock.GetUtcNow();
            write(now);
            Log(found.Report, kind, now, objective is null
                ? new IepChange("comment", IepValue.Of(before), IepValue.Of(after))
                : objective.ChangeOf(kind == IepHistoryKind.ReportNoteChanged ? "note" : "comment", IepValue.Of(before), IepValue.Of(after)));
            await db.SaveChangesAsync(ct);
        }

        return await reports.ItemAsync(found.Report.Id, found.Rights, ct);
    }

    private static string PeriodOf(ProgressReport report) =>
        string.Create(CultureInfo.InvariantCulture, $"{report.FirstDay:yyyy-MM-dd}/{report.LastDay:yyyy-MM-dd}");
}

internal sealed class CreateProgressReportValidator : AbstractValidator<CreateProgressReportCommand>
{
    public CreateProgressReportValidator()
    {
        RuleFor(c => c.FirstDay).NotNull();
        RuleFor(c => c.LastDay).NotNull().GreaterThanOrEqualTo(c => c.FirstDay);
    }
}

internal sealed class CreateProgressReportHandler(
    IepDbContext db, IepAccess access, ReportWrites writes, ProgressReportReads reports, BranchDateReads dates, IReportRequests requests, TimeProvider clock)
    : ICommandHandler<CreateProgressReportCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(CreateProgressReportCommand command, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.LockIepAsync(command.IepId, ct);
        if (IepAccess.RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal)
        {
            return refusal;
        }

        // Somebody can have deleted it while this waited for the lock.
        if (await db.Ieps.AsNoTracking().SingleOrDefaultAsync(i => i.Id == command.IepId, ct) is not { } iep)
        {
            return IepErrors.IepNotFound;
        }

        if (iep.Status is not (IepStatus.Active or IepStatus.Completed))
        {
            return IepErrors.ReportOnActiveOrCompletedOnly;
        }

        BranchClock branch = await dates.ClockAsync(rights.Student!, ct);
        ReportPeriod period = new(command.FirstDay!.Value, command.LastDay!.Value);
        DateOnly last = new[] { branch.Today, iep.LastSessionDay!.Value, branch.DateOf(iep.EndedAt) ?? DateOnly.MaxValue }.Min();
        if (period.FirstDay < iep.StartDate!.Value || period.LastDay > last)
        {
            return IepErrors.ReportPeriodOutside(iep.StartDate.Value, last);
        }

        if (!await db.Sessions.OfIep(db, iep.Id).CompleteIn(period).AnyAsync(ct))
        {
            return IepErrors.ReportWithoutSession;
        }

        if (command.ReportRequestId is { } request
            && (await requests.GetStudentsAsync([request], ct)).GetValueOrDefault(request) != iep.StudentId)
        {
            return IepErrors.ReportRequestNotOffered;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var report = ProgressReport.Of(iep.Id, ReportKind.OnDemand, null, period, writes.UserId, now, reportRequestId: command.ReportRequestId);
        db.ProgressReports.Add(report);
        writes.Log(report, IepHistoryKind.ReportCreated, now);
        await db.SaveChangesAsync(ct);
        return await reports.ItemAsync(report.Id, rights, ct);
    }
}

// ---- reading

internal sealed class GetProgressReportHandler(IepDbContext db, IepAccess access, ProgressReportReads reports) : IQueryHandler<GetProgressReportQuery, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(GetProgressReportQuery query, CancellationToken ct = default)
    {
        var found = await db.ProgressReports.Where(r => r.Id == query.Id).Select(r => new { r.IepId, r.Status }).SingleOrDefaultAsync(ct);
        return found is not null && await access.ToIepAsync(found.IepId, ct) is { } rights && rights.MayReadReport(found.Status)
            ? await reports.ItemAsync(query.Id, rights, ct)
            : IepErrors.ReportNotFound;
    }
}

internal sealed class ListProgressReportsHandler(IepAccess access, ProgressReportReads reports)
    : IQueryHandler<ListProgressReportsQuery, IReadOnlyList<ProgressReportSummary>>
{
    public async Task<Result<IReadOnlyList<ProgressReportSummary>>> HandleAsync(ListProgressReportsQuery query, CancellationToken ct = default) =>
        await access.ToIepAsync(query.IepId, ct) is { Right: not IepRight.None } rights
            ? Result.Success(await reports.ListAsync(query.IepId, rights, ct))
            : IepErrors.IepNotFound;
}

internal sealed class ListReportsToPublishHandler(IepDbContext db, IepAccess access) : IQueryHandler<ListReportsToPublishQuery, IReadOnlyList<ReportToPublish>>
{
    public async Task<Result<IReadOnlyList<ReportToPublish>>> HandleAsync(ListReportsToPublishQuery query, CancellationToken ct = default)
    {
        var drafts = await db.ProgressReports.AsNoTracking().Where(r => r.Status == ReportStatus.Draft)
            .Join(db.Ieps, r => r.IepId, i => i.Id, (r, i) => new { Report = r, i.StudentId })
            .OrderBy(r => r.Report.CreatedAt).ThenBy(r => r.Report.Id).ToListAsync(ct);
        var students = (await access.SupervisesAsync([.. drafts.Select(r => r.StudentId).Distinct()], ct)).ToDictionary(s => s.Id);
        return Result.Success<IReadOnlyList<ReportToPublish>>(
        [
            .. drafts.Where(d => students.ContainsKey(d.StudentId)).Select(d => (d.Report, Student: students[d.StudentId]))
                .Select(d => new ReportToPublish(
                    d.Report.Id, d.Report.IepId, IepReads.StudentOf(d.Student), d.Report.Kind.ToString(), ProgressReportReads.TermOf(d.Report),
                    d.Report.VersionNumber, d.Report.FirstDay, d.Report.LastDay, d.Report.CreatedAt)),
        ]);
    }
}

// ---- the texts

internal sealed class WriteReportCommentValidator : AbstractValidator<WriteReportCommentCommand>
{
    public WriteReportCommentValidator() => RuleFor(c => c.Text).MaximumLength(Written.NoteMaxLength);
}

internal sealed class WriteReportCommentHandler(ReportWrites writes) : ICommandHandler<WriteReportCommentCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(WriteReportCommentCommand command, CancellationToken ct = default)
    {
        Result<ReportToChange> found = await writes.FindForSupervisorAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (ProgressReport report, string? text) = (found.Value!.Report, Written.OrNull(command.Text));
        return await writes.SaveTextAsync(
            found.Value, IepHistoryKind.ReportCommentChanged, null, report.OverallComment, text, now => report.Comment(text, now), ct);
    }
}

internal sealed class WriteReportObjectiveCommentValidator : AbstractValidator<WriteReportObjectiveCommentCommand>
{
    public WriteReportObjectiveCommentValidator() => RuleFor(c => c.Text).MaximumLength(Written.NoteMaxLength);
}

internal sealed class WriteReportObjectiveCommentHandler(ReportWrites writes) : ICommandHandler<WriteReportObjectiveCommentCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(WriteReportObjectiveCommentCommand command, CancellationToken ct = default)
    {
        Result<(ReportToChange, IepObjective)> found = await writes.FindToCommentAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (ReportToChange change, IepObjective objective) = found.Value;
        (ProgressReport report, string? text) = (change.Report, Written.OrNull(command.Text));
        return await writes.SaveTextAsync(
            change, IepHistoryKind.ReportCommentChanged, objective, report.Comments.SingleOrDefault(c => c.ObjectiveId == objective.Id)?.Text, text,
            now => report.CommentOn(objective.Id, text, writes.UserId, now), ct);
    }
}

internal sealed class WriteReportNoteValidator : AbstractValidator<WriteReportNoteCommand>
{
    public WriteReportNoteValidator() => RuleFor(c => c.Text).MaximumLength(Written.NoteMaxLength);
}

internal sealed class WriteReportNoteHandler(ReportWrites writes) : ICommandHandler<WriteReportNoteCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(WriteReportNoteCommand command, CancellationToken ct = default)
    {
        Result<(ReportToChange, IepObjective)> found = await writes.FindToNoteAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (ReportToChange change, IepObjective objective) = found.Value;
        (ProgressReport report, string? text) = (change.Report, Written.OrNull(command.Text));
        return await writes.SaveTextAsync(
            change, IepHistoryKind.ReportNoteChanged, objective, report.Notes.SingleOrDefault(n => n.ObjectiveId == objective.Id)?.Text, text,
            now => report.NoteOn(objective.Id, text, writes.UserId, now), ct);
    }
}

// ---- the decision

internal sealed class PublishProgressReportValidator : AbstractValidator<PublishProgressReportCommand>
{
    public PublishProgressReportValidator() => RuleFor(c => c.Fingerprint).NotEmpty();
}

/// <summary>Stores what the report says at this moment, when it is what the Supervisor read. From here on it is shown from that alone. The version that it
/// follows is replaced by it.</summary>
internal sealed class PublishProgressReportHandler(
    IepDbContext db, ReportWrites writes, ReportContentReads contents, ProgressReportReads reports, IepReads ieps, TimeProvider clock)
    : ICommandHandler<PublishProgressReportCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(PublishProgressReportCommand command, CancellationToken ct = default)
    {
        Result<ReportToChange> found = await writes.FindForSupervisorAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (ProgressReport report, StudentIepRights rights) = found.Value!;
        StudentSummary student = rights.Student!;
        ReportNow now = await contents.OfAsync(report, student, ct);
        Error? refusal = now.Iep.Status is not (IepStatus.Active or IepStatus.Completed) ? IepErrors.ReportOnActiveOrCompletedOnly
            : !now.IsShown ? IepErrors.ReportNotShown
            : report.OverallComment is null ? IepErrors.ReportCommentNeeded
            : now.Content.Fingerprint() != command.Fingerprint ? IepErrors.ReportContentChanged
            : null;
        if (refusal is not null)
        {
            return refusal;
        }

        DateTimeOffset at = clock.GetUtcNow();
        if (report.FollowsId is { } former)
        {
            // Saved first: the database takes one published version at a time.
            (await db.ProgressReports.SingleAsync(r => r.Id == former, ct)).Replace(at);
            await db.SaveChangesAsync(ct);
        }

        IepPerson me = (await ieps.PeopleAsync([writes.UserId], ct))[writes.UserId];
        report.Publish(ReportSnapshot.Of(now.Content, new ReportPerson(me.FullName, me.FullNameEn), now.Objectives), me.Id, at);
        writes.Log(report, IepHistoryKind.ReportPublished, at);
        db.Outbox().Enqueue(new ProgressReportPublished(
            Guid.CreateVersion7(), at, report.Id, report.IepId, student.Id, me.Id, report.FollowsId, report.ReportRequestId));
        await db.SaveChangesAsync(ct);
        return await reports.ItemAsync(report.Id, rights, ct);
    }
}

internal sealed class DiscardProgressReportValidator : AbstractValidator<DiscardProgressReportCommand>
{
    public DiscardProgressReportValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class DiscardProgressReportHandler(IepDbContext db, ReportWrites writes, ProgressReportReads reports, TimeProvider clock)
    : ICommandHandler<DiscardProgressReportCommand, ProgressReportItem>
{
    public async Task<Result<ProgressReportItem>> HandleAsync(DiscardProgressReportCommand command, CancellationToken ct = default)
    {
        Result<ReportToChange> found = await writes.FindForSupervisorAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (ProgressReport report, StudentIepRights rights) = found.Value!;
        (string reason, DateTimeOffset now) = (command.Reason!.Trim(), clock.GetUtcNow());
        report.Discard(reason, writes.UserId, now);
        writes.Log(report, IepHistoryKind.ReportDiscarded, now, new IepChange("reason", null, IepValue.Of(reason)));
        await db.SaveChangesAsync(ct);
        return await reports.ItemAsync(report.Id, rights, ct);
    }
}
