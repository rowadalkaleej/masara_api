using System.Globalization;
using BuildingBlocks.Events;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Identity.Contracts.Users;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Tells staff about an IEP, in the app only, with a link to it, and the guardians by the rule for what they are newly shown. The
/// module sends it itself, as Conversations does, because Notifications comes before it in the order of the modules.</summary>
internal sealed class IepMessageWrites(
    IStudentDirectory students, IUserDirectory users, CareTeamReads careTeams, GroupTeacherReads groupTeachers, ISpecialEducationSupervision supervision,
    INotificationSender sender)
{
    public static string LinkTo(Guid iepId) => $"/iep/ieps/{iepId}";

    /// <summary>The page of one session.</summary>
    public static string SessionLinkTo(Guid sessionId) => $"/iep/sessions/{sessionId}";

    /// <summary>The view of the teachers of the student's group, who do not open the IEP.</summary>
    public static string ClassLinkTo(Guid studentId) => $"/iep/students/{studentId}/accommodations";

    /// <param name="except">Who acted; null when nobody did.</param>
    /// <param name="subjectId">What it is about, when that is one thing on the IEP and not the whole IEP.</param>
    /// <param name="more">What else the text names.</param>
    /// <param name="link">Null for the IEP. What is marked later has to go by the same link.</param>
    /// <param name="also">A care team member who is told beside them, while they have access.</param>
    public async Task ToSupervisorsAsync(
        Guid studentId, Guid iepId, string key, Guid? except, CancellationToken ct, DateOnly? date = null, Guid? subjectId = null,
        IReadOnlyDictionary<string, string>? more = null, string? link = null, Guid? also = null)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            IEnumerable<Guid> to = await users.GetSupervisorsOfBranchAsync(student.BranchId, ct);
            if (also is { } member && (await careTeams.WithAccessAsync(student, ct)).Contains(member))
            {
                to = to.Append(member);
            }

            await SendAsync(student, iepId, key, to, except, subjectId ?? iepId, ct, date, more: more, link: link);
        }
    }

    /// <summary>The teachers of the student's group, with a link to their view. Not those who read the whole IEP as a care team member: they
    /// are told of every edit.</summary>
    /// <param name="except">Who acted.</param>
    public async Task ToGroupTeachersAsync(Guid studentId, Guid iepId, Guid except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(student, ct);
            await SendAsync(
                student, iepId, NotificationTemplateKeys.IepClassAccommodations,
                (await groupTeachers.OfAsync([student], ct))[student.Id].Where(t => !careTeam.Contains(t)), except, iepId, ct, link: ClassLinkTo(studentId));
        }
    }

    /// <summary>The members who read the IEP: those who work in the student's branch.</summary>
    /// <param name="except">Who acted; null when nobody did.</param>
    public async Task ToCareTeamAsync(Guid studentId, Guid iepId, string key, Guid? except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await SendAsync(student, iepId, key, await careTeams.WithAccessAsync(student, ct), except, iepId, ct);
        }
    }

    /// <summary>The Supervisors and the care team, each once, about something that nobody did.</summary>
    public async Task ToStaffAsync(Guid studentId, Guid iepId, string key, DateOnly date, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            IEnumerable<Guid> staff = [.. await users.GetSupervisorsOfBranchAsync(student.BranchId, ct), .. await careTeams.WithAccessAsync(student, ct)];
            await SendAsync(student, iepId, key, staff, null, iepId, ct, date);
        }
    }

    /// <summary>The reason of a rejection as a message says it. For a <see cref="SystemRejection"/>, which is a code everywhere else, it has words.</summary>
    /// <param name="written">Null when the system rejected it.</param>
    public static IepText ReasonOf(string? written) =>
        written is null ? new IepText("انتهت الخطة قبل البتّ فيه.", "The IEP ended before a decision was made.") : new IepText(written, written);

    /// <summary>One person about something that they wrote or proposed, while they work on the IEP: as a care team member with access, or as a Supervisor
    /// of the student.</summary>
    /// <param name="subjectId">Null when there is nothing left to do about it: the message is then news, which nothing handles.</param>
    /// <param name="reason">Null when nothing was rejected.</param>
    /// <param name="link">Null for the IEP.</param>
    public async Task ToOneAsync(
        Guid userId, Guid studentId, Guid iepId, Guid? subjectId, string key, IepText? reason, CancellationToken ct, string? link = null)
    {
        if (await FindAsync(studentId, ct) is { } student
            && (await supervision.CanActAsSupervisorAsync(userId, student.Id, ct) || (await careTeams.WithAccessAsync(student, ct)).Contains(userId)))
        {
            await SendAsync(student, iepId, key, [userId], null, subjectId, ct, reason: reason, link: link);
        }
    }

    /// <summary>The page on which the guardians read what they are shown of the IEPs of their child.</summary>
    public static string GuardianLinkTo(Guid studentId) => $"/my-children/{studentId}/iep";

    /// <summary>The guardians who see the student among their children, with a link to their page of the IEP: at most one a day outside the
    /// app.</summary>
    /// <param name="except">Who acted. They may be one of them.</param>
    /// <param name="unlessUnread">Not who has a message of today that leads there and that they did not read.</param>
    public async Task ToGuardiansAsync(Guid studentId, string key, Guid except, bool unlessUnread, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await sender.SendNewlyShownAsync(
                [.. (await students.GetGuardiansSeeingAsync(studentId, ct)).Where(g => g != except)], key, DataOf(student), student.Id, student.BranchId,
                GuardianLinkTo(studentId), unlessUnread, ct);
        }
    }

    /// <summary>The page on which the guardians read the week of their child.</summary>
    /// <param name="day">Any day of the week.</param>
    public static string WeekLinkTo(Guid studentId, DateOnly day) => $"/my-children/{studentId}/week?week={ClassScheduleLinks.TextOf(day)}";

    /// <summary>The same guardians in the app only, that something changed in a week. Not who did not read yet that something did.</summary>
    /// <param name="firstDay">Of the week.</param>
    /// <param name="except">Who acted. They may be one of them.</param>
    public Task OfWeekAsync(Guid studentId, DateOnly firstDay, Guid except, CancellationToken ct) =>
        OfWeekAsync(studentId, NotificationTemplateKeys.IepWeekChanged, firstDay, except, ct);

    /// <summary>The same guardians in the app only, that a session is no longer on this day.</summary>
    public Task OfDayWithoutSessionAsync(Guid studentId, DateOnly day, Guid except, CancellationToken ct) =>
        OfWeekAsync(studentId, NotificationTemplateKeys.IepSessionOffDay, day, except, ct);

    private async Task OfWeekAsync(Guid studentId, string key, DateOnly day, Guid except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await sender.SendInAppUnlessUnreadAsync(
                [.. (await students.GetGuardiansSeeingAsync(studentId, ct)).Where(g => g != except)], key,
                new Dictionary<string, string>(DataOf(student)) { ["date"] = ClassScheduleLinks.TextOf(day) }, WeekLinkTo(studentId, day),
                studentId, asGuardians: true, ct);
        }
    }

    /// <summary>The page of a guardian for one progress report.</summary>
    public static string ReportLinkTo(Guid studentId, Guid reportId) => $"/my-children/{studentId}/iep/reports/{reportId}";

    /// <summary>The same guardians about a published report, also who published it. In the app and on the main channel each time: the limit of one a day is
    /// for news of the IEP itself.</summary>
    /// <param name="key">That it is new, or an updated version.</param>
    /// <param name="opened">Those who read it already.</param>
    public async Task OfReportAsync(Guid studentId, Guid reportId, string key, IReadOnlyCollection<Guid> opened, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await sender.SendAsync(
                [.. (await students.GetGuardiansSeeingAsync(studentId, ct)).Except(opened)], key, DataOf(student), student.Id, ReportLinkTo(studentId, reportId),
                reportId, asGuardians: true, ct);
        }
    }

    /// <summary>The same guardians in the app only, that a report is no longer there. The link leads to the list of the child's reports on their page of the IEP.
    /// It is not the link of that page itself: an unread message with that one holds back the news of the same day.</summary>
    public async Task OfWithdrawnReportAsync(Guid studentId, Guid reportId, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await sender.SendInAppAsync(
                await students.GetGuardiansSeeingAsync(studentId, ct), NotificationTemplateKeys.IepReportWithdrawn, DataOf(student), student.Id,
                $"{GuardianLinkTo(studentId)}#reports", reportId, asGuardians: true, ct);
        }
    }

    /// <summary>The same guardians, that they are shown a file of a session: none to who has not read such a message of the same day. Outside the app it is one of the news
    /// of the day. The link leads to the sessions on their page of the IEP, and not to that page alone, for the reason of <see cref="OfWithdrawnReportAsync"/>.</summary>
    /// <param name="except">Who acted. They may be one of them.</param>
    public async Task OfSessionFileAsync(Guid studentId, Guid except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await sender.SendNewlyShownAsync(
                [.. (await students.GetGuardiansSeeingAsync(studentId, ct)).Where(g => g != except)], NotificationTemplateKeys.IepSessionFileToSee, DataOf(student),
                student.Id, student.BranchId, $"{GuardianLinkTo(studentId)}#sessions", unlessUnread: true, ct);
        }
    }

    private async Task<StudentSummary?> FindAsync(Guid studentId, CancellationToken ct) => (await students.GetAsync([studentId], ct)).SingleOrDefault();

    private Task SendAsync(
        StudentSummary student, Guid iepId, string key, IEnumerable<Guid> to, Guid? except, Guid? subjectId, CancellationToken ct, DateOnly? date = null,
        IepText? reason = null, IReadOnlyDictionary<string, string>? more = null, string? link = null) =>
        sender.SendInAppAsync(
            [.. to.Where(u => u != except).Distinct()], key,
            new Dictionary<string, string>(DataOf(student).Concat(more ?? new Dictionary<string, string>()))
            {
                ["date"] = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                ["reasonAr"] = reason?.Ar ?? string.Empty,
                ["reasonEn"] = reason?.En ?? string.Empty,
            },
            student.Id, link ?? LinkTo(iepId), subjectId, ct: ct);

    private static Dictionary<string, string> DataOf(StudentSummary student) => new()
    {
        ["studentAr"] = student.FullNameAr,
        ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
        ["number"] = student.StudentNumber,
    };
}

/// <summary>Tells the Supervisors of the student's branch that there is a Draft to finish. Not the one who approved the diagnosis or had it made:
/// they know. Nobody when it is no longer a Draft by now.</summary>
internal sealed class IepDraftCreatedNotification(IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<IepDraftCreated>
{
    public async Task HandleAsync(IepDraftCreated e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await work.IsDraftAsync(e.IepId, ct))
        {
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepDraftCreated, e.ApprovedBy, ct);
        }
    }
}

/// <summary>Tells the guardians that they can read the IEP. Not when it was hidden again by now.</summary>
internal sealed class IepShownToGuardianNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<IepShownToGuardian>
{
    public async Task HandleAsync(IepShownToGuardian e, CancellationToken ct)
    {
        if (await db.Ieps.AsNoTracking().SingleOrDefaultAsync(i => i.Id == e.IepId, ct) is { IsVisibleToGuardians: true })
        {
            await messages.ToGuardiansAsync(e.StudentId, NotificationTemplateKeys.IepToRead, e.By, unlessUnread: false, ct);
        }
    }
}

/// <summary>Not when it was deleted by now.</summary>
internal sealed class IepEditedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<IepEdited>
{
    public async Task HandleAsync(IepEdited e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Ieps.AnyAsync(i => i.Id == e.IepId, ct))
        {
            await messages.ToCareTeamAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepEdited, e.By, ct);
        }
    }
}

/// <summary>Not when it is no longer a Draft by now.</summary>
internal sealed class IepActivationNearNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<IepActivationNear>
{
    public async Task HandleAsync(IepActivationNear e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Ieps.Where(i => i.Id == e.IepId && i.Status == IepStatus.Draft).Select(i => (DateOnly?)i.ActivateBy).SingleOrDefaultAsync(ct) is { } activateBy)
        {
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepActivationNear, null, ct, activateBy);
        }
    }
}

/// <summary>Not when it was decided or withdrawn by now, nor when it was sent again since: that has an event of its own.</summary>
internal sealed class PendingObjectiveSentNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<PendingObjectiveSent>
{
    public async Task HandleAsync(PendingObjectiveSent e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Objectives.AnyAsync(o => o.Id == e.ObjectiveId && o.OwnText == OwnTextState.Waiting && o.SentAt <= e.OccurredAtUtc, ct))
        {
            await work.MarkPendingObjectivesAsync(e.IepId, OwnTextState.Waiting, e.ObjectiveId, ct);
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepPendingObjectiveSent, e.By, ct, subjectId: e.ObjectiveId);
        }
    }
}

/// <summary>Tells the Supervisors and the care team that the IEP is near its end. Not when it ended or got another end date by now: that one has
/// an event of its own. What was told of an earlier date is handled.</summary>
internal sealed class IepNoticeStartedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<IepNoticeStarted>
{
    public async Task HandleAsync(IepNoticeStarted e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Ieps.AnyAsync(i => i.Id == e.IepId && i.Status == IepStatus.Active && i.EndDate == e.EndDate, ct))
        {
            await work.MarkNoticeAsync(e.IepId, toldAnew: true, ct);
            await messages.ToStaffAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepNoticeStarted, e.EndDate, ct);
        }
    }
}

/// <summary>Reminds the Supervisors that they can review the IEP. Not when it ended or somebody recorded a review by now. The reminder of the
/// term before is handled.</summary>
internal sealed class IepReviewReminderNotification(IStudentDirectory students, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<IepTermEndNear>
{
    public async Task HandleAsync(IepTermEndNear e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        StudentSummary student = (await students.GetAsync([e.StudentId], ct)).Single();
        if (await work.WantsReviewAsync(student, e.IepId, ct))
        {
            await work.MarkAsync(NotificationTemplateKeys.IepReviewReminder, e.IepId, waits: false, ct);
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepReviewReminder, null, ct, e.TermEnd);
        }
    }
}

/// <summary>Tells the author, unless they rejected it themselves or no longer work on the IEP. Not when it was sent again or withdrawn by
/// now, also when it was rejected once more since. Once the IEP ended it is only news: nobody can send the objective again.</summary>
internal sealed class PendingObjectiveRejectedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<PendingObjectiveRejected>
{
    public async Task HandleAsync(PendingObjectiveRejected e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        var rejected = await db.Objectives.Where(o => o.Id == e.ObjectiveId && o.OwnText == OwnTextState.Rejected && o.DecidedAt <= e.OccurredAtUtc)
            .Select(o => new
            {
                AuthorId = o.AuthorId!.Value,
                o.RejectReason,
                IsOpen = db.Ieps.Any(i => i.Id == o.IepId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active)),
            }).SingleOrDefaultAsync(ct);
        if (rejected is null)
        {
            return;
        }

        await work.MarkPendingObjectivesAsync(e.IepId, OwnTextState.Rejected, e.ObjectiveId, ct);
        if (rejected.AuthorId != e.By)
        {
            await messages.ToOneAsync(
                rejected.AuthorId, e.StudentId, e.IepId, rejected.IsOpen ? e.ObjectiveId : null, NotificationTemplateKeys.IepPendingObjectiveRejected,
                IepMessageWrites.ReasonOf(rejected.RejectReason), ct);
        }
    }
}

/// <summary>Asks the Supervisors to give the objectives of someone who left the care team to somebody else. The objectives keep the
/// name until then. Not when they are back on the care team by now. One that was reopened since they left was Mastered then:
/// <see cref="ReopenedToReassignNotification"/> tells of it.</summary>
internal sealed class ObjectivesLeftToReassignNotification(IepDbContext db, ICareTeamDirectory careTeams, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<CareTeamMemberLeft>
{
    public async Task HandleAsync(CareTeamMemberLeft e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        Guid[] ieps = await db.Ieps
            .Where(i => i.StudentId == e.StudentId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active)
                && i.Objectives.Any(o => o.ResponsibleId == e.UserId && o.Status != IepObjectiveStatus.Mastered && o.Status != IepObjectiveStatus.Stopped
                    && (o.ReopenedAt == null || o.ReopenedAt < e.OccurredAtUtc)))
            .OrderBy(i => i.CreatedAt).Select(i => i.Id).ToArrayAsync(ct);
        if (ieps.Length == 0 || (await careTeams.GetMembersAsync([e.StudentId], ct)).Any(m => m.UserId == e.UserId))
        {
            return;
        }

        foreach (Guid iep in ieps)
        {
            await messages.ToSupervisorsAsync(e.StudentId, iep, NotificationTemplateKeys.IepObjectivesToReassign, e.By, ct);
        }
    }
}

/// <summary>The same for one that was reopened after they had left.</summary>
internal sealed class ReopenedToReassignNotification(IepDbContext db, ICareTeamDirectory careTeams, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<ReopenedObjectiveToReassign>
{
    public async Task HandleAsync(ReopenedObjectiveToReassign e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        bool waits = await db.Ieps.AnyAsync(
            i => i.Id == e.IepId && i.Status == IepStatus.Active
                && i.Objectives.Any(o => o.ResponsibleId == e.UserId && o.Status != IepObjectiveStatus.Mastered && o.Status != IepObjectiveStatus.Stopped), ct);
        if (waits && (await careTeams.GetMembersAsync([e.StudentId], ct)).All(m => m.UserId != e.UserId))
        {
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepObjectivesToReassign, e.By, ct);
        }
    }
}
