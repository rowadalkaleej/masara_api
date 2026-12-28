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
internal sealed class ProgressReportReads(IepDbContext db, ReportContentReads contents, IepReads ieps, IReportDiscussions discussions)
{
    /// <param name="access">The caller's, to the student of the IEP. They may read the report.</param>
    public async Task<ProgressReportItem> ItemAsync(Guid id, StudentIepRights access, CancellationToken ct)
    {
        ProgressReport report = await db.ProgressReports.AsNoTracking().Include(r => r.Comments).Include(r => r.Notes).AsSplitQuery().SingleAsync(r => r.Id == id, ct);
        List<ReportOpening> openings = await db.ReportOpenings.AsNoTracking().Where(o => o.ReportId == id)
            .OrderBy(o => o.OpenedAt).ThenBy(o => o.GuardianId).ToListAsync(ct);
        ReportSnapshot? published = report.Snapshot is { } json ? ReportSnapshot.Read(json) : null;
        ReportNow? now = published is null ? await contents.OfAsync(report, access.Student!, ct) : null;
        ReportNote[] notes = [.. report.Notes.Where(n => n.Text is not null)];
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            [
                report.CreatedBy, .. new[] { report.PublishedBy, report.DiscardedBy }.OfType<Guid>(), .. openings.Select(o => o.GuardianId),
                .. notes.Select(n => n.WrittenBy),
            ], ct);

        bool isDraft = report.Status == ReportStatus.Draft;
        ReportContent content = published?.Content ?? now!.Content;

        // A care team member who was not added to the conversation does not learn that there is one.
        bool maySeeDiscussion = access.Right == IepRight.Change || access.MemberId is null;
        return new ProgressReportItem(
            report.Id, report.IepId, IepReads.StudentOf(access.Student!), report.Status.ToString(), GuardianReportReads.ContentOf(content),
            [.. (published?.Objectives ?? now!.Objectives).Select(ObjectiveOf)], isDraft ? content.Fingerprint() : null, now?.IsShown ?? true,
            new ReportDecision(people[report.CreatedBy], report.CreatedAt),
            report.PublishedBy is { } publishedBy ? new ReportDecision(people[publishedBy], report.PublishedAt!.Value) : null,
            report.DiscardedBy is { } discardedBy ? new ReportDiscard(report.DiscardReason!, people[discardedBy], report.DiscardedAt!.Value) : null,
            [.. openings.Select(o => new ReportOpeningItem(people.GetValueOrDefault(o.GuardianId), o.OpenedAt))],
            published is not null && maySeeDiscussion && (await discussions.GetAsync([id], ct)).TryGetValue(id, out Guid discussion) ? discussion : null,
            CanEdit: isDraft && access.Right == IepRight.Change, report.Version);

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
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(reports.Select(r => r.CreatedBy), ct);
        return reports.ConvertAll(r => new ProgressReportSummary(
            r.Id, r.Status.ToString(), r.FirstDay, r.LastDay, new ReportDecision(people[r.CreatedBy], r.CreatedAt), r.PublishedAt, r.DiscardedAt));
    }
}

/// <summary>What the guardians read of a published report, from what was stored of it and nothing else.</summary>
internal sealed class GuardianReportReads(IepDbContext db, IReportDiscussions discussions)
{
    /// <summary>Those of the student that are published.</summary>
    public IQueryable<ProgressReport> PublishedOf(IReadOnlyCollection<Guid> studentIds) => db.ProgressReports.AsNoTracking()
        .Where(r => r.Status == ReportStatus.Published && db.Ieps.Any(i => i.Id == r.IepId && studentIds.Contains(i.StudentId)));

    public async Task<GuardianReport> ItemAsync(ProgressReport report, CancellationToken ct)
    {
        var snapshot = ReportSnapshot.Read(report.Snapshot!);
        return new GuardianReport(
            report.Id, ContentOf(snapshot.Content), new GuardianProvider(snapshot.Supervisor.Name, snapshot.Supervisor.NameEn), report.PublishedAt!.Value,
            (await discussions.GetAsync([report.Id], ct)).TryGetValue(report.Id, out Guid discussion) ? discussion : null);
    }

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
            : null);

    private static GuardianReportResult? ResultOf(ReportResult? result) => result is null ? null : new GuardianReportResult(result.Value, result.On);

    private static IepText TextOf(BilingualText text) => new(text.Ar, text.En);
}
