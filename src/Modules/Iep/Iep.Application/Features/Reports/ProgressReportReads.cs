using Iep.Application.Features.Ieps;
using Iep.Contracts;
using Iep.Contracts.Ieps;
using Iep.Contracts.Reports;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Reports;

/// <summary>A progress report as the staff read it.</summary>
internal sealed class ProgressReportReads(
    IepDbContext db, ReportContentReads contents, IepReads ieps, IReportDiscussions discussions, IReportRequests requests, ReportChangeReads changes,
    StaffViewReads staffView, BranchDateReads dates)
{
    /// <param name="access">The caller's, to the student of the IEP. They may read the report.</param>
    public async Task<ProgressReportItem> ItemAsync(Guid id, StudentIepRights access, CancellationToken ct)
    {
        ProgressReport report = await db.ProgressReports.AsNoTracking().Include(r => r.Comments).Include(r => r.Notes).AsSplitQuery().SingleAsync(r => r.Id == id, ct);
        var line = await db.ProgressReports.AsNoTracking().Where(r => r.RootId == report.RootId && r.Status != ReportStatus.Discarded)
            .OrderByDescending(r => r.VersionNumber).Select(r => new { r.Id, r.VersionNumber, r.Status, r.PublishedAt, r.IepReopenedAt, r.FollowsId }).ToListAsync(ct);
        List<ReportOpening> openings = await db.ReportOpenings.AsNoTracking().Where(o => o.ReportId == id)
            .OrderBy(o => o.OpenedAt).ThenBy(o => o.GuardianId).ToListAsync(ct);
        ReportSnapshot? published = report.Snapshot is { } json ? ReportSnapshot.Read(json) : null;
        ReportNow? now = published is null ? await contents.OfAsync(report, access.Student!, ct) : null;
        ReportNote[] notes = [.. report.Notes.Where(n => n.Text is not null)];
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            [
                .. new[] { report.CreatedBy, report.PublishedBy, report.DiscardedBy, report.WithdrawnBy }.OfType<Guid>(), .. openings.Select(o => o.GuardianId),
                .. notes.Select(n => n.WrittenBy),
            ], ct);
        TimeZoneInfo zone = await dates.ZoneAsync(access.Student!.BranchId, ct);

        IepStatus iep = await db.Ieps.Where(i => i.Id == report.IepId).Select(i => i.Status).SingleAsync(ct);
        Guid? draftAfter = line.Find(v => v.FollowsId == id && v.Status == ReportStatus.Draft)?.Id;
        bool isDraft = report.Status == ReportStatus.Draft;
        bool mayChange = access.Right == IepRight.Change;
        ReportContent content = published?.Content ?? now!.Content;
        IReadOnlyList<ReportObjective> objectives = published?.Objectives ?? now!.Objectives;

        // On one that is out of use nobody decides anything.
        StaffView? view = isDraft || report.Status == ReportStatus.Published ? await staffView.OfAsync(report, objectives, access, zone, ct) : null;

        // A care team member who was not added to the conversation does not learn that there is one.
        bool maySeeDiscussion = mayChange || access.MemberId is null;
        return new ProgressReportItem(
            report.Id, report.IepId, IepReads.StudentOf(access.Student!), report.Kind.ToString(), TermOf(report), report.Status.ToString(),
            GuardianReportReads.ContentOf(content), [.. objectives.Select(ObjectiveOf)],
            isDraft ? content.Fingerprint() : null, now?.IsShown ?? true, CreatedOf(report, people),
            report.PublishedBy is { } publishedBy ? new ReportDecision(people[publishedBy], report.PublishedAt!.Value) : null,
            report.DiscardedAt is { } discardedAt
                ? new ReportDiscard(report.DiscardReason, report.DiscardCode?.ToString(), report.DiscardedBy is { } discardedBy ? people[discardedBy] : null, discardedAt)
                : null,
            report.WithdrawnBy is { } withdrawnBy ? new ReportWithdrawal(report.WithdrawReason!, people[withdrawnBy], report.WithdrawnAt!.Value) : null,
            [.. openings.Select(o => new ReportOpeningItem(people.GetValueOrDefault(o.GuardianId), o.OpenedAt))],
            published is not null && maySeeDiscussion && (await discussions.GetAsync([report.RootId], ct)).TryGetValue(report.RootId, out Guid discussion)
                ? discussion : null,
            mayChange && report.ReportRequestId is { } request && (await requests.GetStudentsAsync([request], ct)).GetValueOrDefault(request) == access.Student!.Id
                ? request : null,
            BranchDateReads.DateIn(zone, report.IepReopenedAt), report.AwaitsNewFinal(draftAfter, iep), report.IepReopeningReason,
            DataChanged: (await changes.OfAsync(report.IepId, [report], ct)).Contains(id), report.VersionNumber,
            [
                .. line.Where(v => access.MayReadReport(v.Status))
                    .Select(v => new ReportVersionItem(v.Id, v.VersionNumber, v.Status.ToString(), v.PublishedAt, BranchDateReads.DateIn(zone, v.IepReopenedAt))),
            ],
            report.FollowsId, CanEdit: isDraft && mayChange,
            AllowsNewVersion: report.NextVersionRefusal(null, iep) is null, CanMakeNewVersion: mayChange && report.NextVersionRefusal(draftAfter, iep) is null,
            CanWithdraw: mayChange && report.Status == ReportStatus.Published,
            CanDecide: mayChange && view is not null, view?.Decisions, view?.Information, report.Version);

        ReportObjectiveItem ObjectiveOf(ReportObjective o)
        {
            ReportNote? note = Array.Find(notes, n => n.ObjectiveId == o.ObjectiveId);
            return new ReportObjectiveItem(
                o.ObjectiveId, new IepText(o.Performance.Ar, o.Performance.En), o.Status.ToString(),
                report.Comments.SingleOrDefault(c => c.ObjectiveId == o.ObjectiveId)?.Text,
                note is null ? null : new ReportNoteItem(note.Text!, people[note.WrittenBy], note.WrittenAt),
                CanNote: isDraft && access.MayNoteOn(now!.Iep.Objectives.Single(i => i.Id == o.ObjectiveId)));
        }
    }

    /// <summary>Those of the IEP that the caller reads, the newest first.</summary>
    public async Task<IReadOnlyList<ProgressReportSummary>> ListAsync(Guid iepId, StudentIepRights access, CancellationToken ct)
    {
        List<ProgressReport> reports =
        [
            .. (await db.ProgressReports.AsNoTracking().Where(r => r.IepId == iepId).OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).ToListAsync(ct))
                .Where(r => access.MayReadReport(r.Status)),
        ];
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(reports.Select(r => r.CreatedBy).OfType<Guid>(), ct);
        TimeZoneInfo zone = await dates.ZoneAsync(access.Student!.BranchId, ct);
        IReadOnlySet<Guid> changed = await changes.OfAsync(iepId, reports, ct);
        return reports.ConvertAll(r => new ProgressReportSummary(
            r.Id, r.Kind.ToString(), TermOf(r), r.Status.ToString(), r.FirstDay, r.LastDay, r.VersionNumber, CreatedOf(r, people), r.PublishedAt, r.DiscardedAt,
            r.ReplacedAt, r.WithdrawnAt, BranchDateReads.DateIn(zone, r.IepReopenedAt), changed.Contains(r.Id)));
    }

    public static ReportTerm? TermOf(ProgressReport report) => report.Term is { } term
        ? new ReportTerm(new IepText(term.Name.Ar, term.Name.En), new IepText(term.AcademicYear.Ar, term.AcademicYear.En)) : null;

    private static ReportCreated CreatedOf(ProgressReport report, IReadOnlyDictionary<Guid, IepPerson> people) =>
        new(report.CreatedBy is { } by ? people[by] : null, report.CreatedAt);
}

/// <summary>What the guardians read of a published report, from what was stored of it and nothing else. Of the versions of a report only one is published, so
/// they never read an older one.</summary>
internal sealed class GuardianReportReads(IepDbContext db, IReportDiscussions discussions, BranchDateReads dates)
{
    /// <summary>Those of the student that are published.</summary>
    public IQueryable<ProgressReport> PublishedOf(IReadOnlyCollection<Guid> studentIds) => db.ProgressReports.AsNoTracking()
        .Where(r => r.Status == ReportStatus.Published && db.Ieps.Any(i => i.Id == r.IepId && studentIds.Contains(i.StudentId)));

    /// <summary>The published one that has this id, or that took the place of the one that has it.</summary>
    public Task<ProgressReport?> FindAsync(Guid studentId, Guid reportId, CancellationToken ct) => PublishedOf([studentId]).SingleOrDefaultAsync(
        r => r.Id == reportId || db.ProgressReports.Any(old => old.Id == reportId && old.RootId == r.RootId && old.Status == ReportStatus.Replaced), ct);

    /// <param name="branchId">Of the student.</param>
    public async Task<GuardianReport> ItemAsync(ProgressReport report, Guid branchId, CancellationToken ct)
    {
        var snapshot = ReportSnapshot.Read(report.Snapshot!);
        TimeZoneInfo zone = await dates.ZoneAsync(branchId, ct);
        IepStatus iep = await db.Ieps.Where(i => i.Id == report.IepId).Select(i => i.Status).SingleAsync(ct);
        Guid? draftAfter = await db.ProgressReports.Where(r => r.FollowsId == report.Id && r.Status == ReportStatus.Draft)
            .Select(r => (Guid?)r.Id).SingleOrDefaultAsync(ct);
        return new GuardianReport(
            report.Id, report.Kind.ToString(), ProgressReportReads.TermOf(report), ContentOf(snapshot.Content),
            new GuardianProvider(snapshot.Supervisor.Name, snapshot.Supervisor.NameEn), report.PublishedAt!.Value,
            UpdatedOn(report.FollowsId, report.PublishedAt.Value, zone),
            BranchDateReads.DateIn(zone, report.IepReopenedAt), report.AwaitsNewFinal(draftAfter, iep),
            (await discussions.GetAsync([report.RootId], ct)).TryGetValue(report.RootId, out Guid discussion) ? discussion : null);
    }

    /// <summary>Those of the child, the newest first.</summary>
    /// <param name="guardianId">Who reads them.</param>
    public async Task<IReadOnlyList<GuardianReportSummary>> ListAsync(StudentSummary student, Guid guardianId, CancellationToken ct)
    {
        var reports = await PublishedOf([student.Id]).OrderByDescending(r => r.PublishedAt).ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id, r.Kind, r.FirstDay, r.LastDay, PublishedAt = r.PublishedAt!.Value, r.FollowsId, r.IepReopenedAt,
                Term = r.TermId == null ? null : new ReportTerm(new IepText(r.TermNameAr, r.TermNameEn), new IepText(r.TermYearAr, r.TermYearEn)),
                IsOpened = db.ReportOpenings.Any(o => o.ReportId == r.Id && o.GuardianId == guardianId),
            }).ToListAsync(ct);
        TimeZoneInfo zone = await dates.ZoneAsync(student.BranchId, ct);
        return reports.ConvertAll(r => new GuardianReportSummary(
            r.Id, r.Kind.ToString(), r.Term, r.FirstDay, r.LastDay, r.PublishedAt, UpdatedOn(r.FollowsId, r.PublishedAt, zone),
            BranchDateReads.DateIn(zone, r.IepReopenedAt), r.IsOpened));
    }

    /// <param name="followsId">Null for a first version, which updates nothing.</param>
    private static DateOnly? UpdatedOn(Guid? followsId, DateTimeOffset publishedAt, TimeZoneInfo zone) =>
        followsId is null ? null : BranchDateReads.DateIn(zone, publishedAt);

    /// <summary>The one place where the content of a report becomes an answer: a Supervisor reads in a Draft exactly what the guardians will read.</summary>
    public static GuardianReportContent ContentOf(ReportContent c) => new(
        c.Period.FirstDay, c.Period.LastDay, new GuardianReportStudent(c.Student.NameAr, c.Student.NameEn, c.Student.Gender),
        c.Headline is { } h ? new GuardianReportHeadline(h.MasteredInPeriod, h.WorkingOn) : null, c.Message, c.Skills?.Select(SkillOf).ToArray(),
        c.AtHome?.Select(a => new GuardianReportActivity(TextOf(a.Skill), TextOf(a.Instruction))).ToArray(),
        c.Sessions is { } s
            ? new GuardianReportSessions(
                s.Total, s.Held, s.NotHeld, [.. s.Reasons.Select(r => new GuardianReportNotHeld(r.Reason.ToString(), r.Count))], s.BeingCompleted, s.NotRecorded)
            : null);

    private static GuardianReportSkill SkillOf(ReportSkill s) => new(
        TextOf(s.Name), s.Status.ToString(), s.Comment,
        s.Changes?.Select(c => new GuardianReportChange(c.Kind.ToString(), c.On, c.From, c.To, c.Reason)).ToArray(),
        s.Progress is { } p
            ? new GuardianReportProgress(
                p.Word.ToString(), p.Steps, p.MeasurementType.ToString(), p.Unit is { } unit ? TextOf(unit) : null, p.Direction, ResultOf(p.Start), ResultOf(p.Now),
                p.Target, ResultOf(p.Baseline), [.. p.Points.Select(point => ResultOf(point)!)], p.Check?.ToString())
            : null,
        s.CarriesOver);

    private static GuardianReportResult? ResultOf(ReportResult? result) => result is null ? null : new GuardianReportResult(result.Value, result.On);

    private static IepText TextOf(BilingualText text) => new(text.Ar, text.En);
}
