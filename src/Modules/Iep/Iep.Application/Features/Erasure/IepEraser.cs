using BuildingBlocks.Erasure;
using BuildingBlocks.Persistence;
using Iep.Application.Features.Ieps;
using Iep.Domain.Erasure;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Erasure;

/// <summary>Every IEP of the student with its sessions. The results stay, anonymous. The medical support goes with the medical records.</summary>
internal sealed class IepEraser(IepDbContext db) : IStudentEraser
{
    public async Task EraseAsync(StudentErasure erasure, CancellationToken ct)
    {
        await AmbientTransactions.EnlistAsync(db, ct);
        await db.Database.LockAsync(IepLocks.Student, erasure.StudentId, ct);
        await SayWhatGoesAsync(erasure, ct);
        await CopyAsync(erasure, ct);
        await DeleteAsync(erasure.StudentId, erasure.At, ct);
        if (erasure.Medical)
        {
            await db.KeptMedicalSupport.Where(m => m.StudentId == erasure.StudentId).ExecuteDeleteAsync(ct);
        }
    }

    private IQueryable<Guid> IepsOf(Guid student) => db.Ieps.Where(i => i.StudentId == student).Select(i => i.Id);

    private IQueryable<Guid> SessionsOf(Guid student)
    {
        IQueryable<Guid> ieps = IepsOf(student);
        return db.Sessions.Where(s => db.SessionServices.Any(x => x.Id == s.SessionServiceId && ieps.Contains(x.IepId))).Select(s => s.Id);
    }

    private async Task SayWhatGoesAsync(StudentErasure erasure, CancellationToken ct)
    {
        IQueryable<Guid> ieps = IepsOf(erasure.StudentId);
        List<IepDeletion> deleted = await db.Deletions.AsNoTracking().Where(d => d.StudentId == erasure.StudentId).ToListAsync(ct);
        foreach (Guid user in deleted.SelectMany(d => d.PrintedBy).Union(await db.Printings.Where(p => ieps.Contains(p.IepId)).Select(p => p.PrintedBy).ToListAsync(ct)))
        {
            erasure.Received(RecipientKind.PrintedIep, user);
        }

        foreach (string centre in await db.SupportServices.Where(s => ieps.Contains(s.IepId) && s.OutsideCentre != null).Select(s => s.OutsideCentre!).Distinct().ToListAsync(ct))
        {
            erasure.Received(RecipientKind.OutsideCentre, centre);
        }

        erasure.Removed(deleted.Select(d => d.IepId));
        erasure.Removed(await ieps.ToListAsync(ct));
        erasure.Removed(await SessionsOf(erasure.StudentId).ToListAsync(ct));
        erasure.Removed(await db.ProgressReports.Where(r => ieps.Contains(r.IepId)).Select(r => r.Id).ToListAsync(ct));
        erasure.Removed(await db.Objectives.Where(o => ieps.Contains(o.IepId)).Select(o => o.Id).ToListAsync(ct));
        erasure.RemovedFiles(await db.ClassTimetables.Where(f => ieps.Contains(f.IepId)).Select(f => f.StorageKey).ToListAsync(ct));
        erasure.RemovedFiles(await db.MeetingCopies.Where(f => ieps.Contains(f.IepId)).Select(f => f.StorageKey).ToListAsync(ct));
        erasure.RemovedFiles(await db.ReviewFiles.Where(f => ieps.Contains(f.IepId)).Select(f => f.StorageKey).ToListAsync(ct));
        IQueryable<Guid> sessions = SessionsOf(erasure.StudentId);
        erasure.RemovedFiles(await db.SessionFiles.Where(f => sessions.Contains(f.SessionId)).Select(f => f.StorageKey).ToListAsync(ct));
    }

    private async Task CopyAsync(StudentErasure erasure, CancellationToken ct)
    {
        var plans = await db.Ieps.Where(i => i.StudentId == erasure.StudentId).Select(i => new { i.Id, i.Status, i.StartDate, i.EndDate }).ToListAsync(ct);
        Guid[] ids = [.. plans.Select(i => i.Id)];
        if (!erasure.Medical)
        {
            Dictionary<Guid, MedicalSupport> support = await db.MedicalSupport.AsNoTracking().Where(m => ids.Contains(m.IepId)).ToDictionaryAsync(m => m.IepId, ct);
            db.KeptMedicalSupport.AddRange(plans.Where(i => support.ContainsKey(i.Id)).Select(i => new KeptMedicalSupport
            {
                Id = Guid.CreateVersion7(),
                StudentId = erasure.StudentId,
                Year = i.StartDate?.Year,
                StaffNote = support[i.Id].StaffNote,
                Medications = support[i.Id].Medications,
            }));
        }

        if (erasure.LeavesResults)
        {
            await CopyResultsAsync(erasure.HidesDiagnosis, [.. plans.Where(i => i.Status != IepStatus.Draft).Select(i => (i.Id, new AnonymousIep
            {
                AnonymousStudentId = erasure.AnonymousId,
                Status = i.Status,
                StartMonth = i.StartDate is { } start ? AnonymousIep.MonthOf(start) : null,
                EndMonth = i.EndDate is { } end ? AnonymousIep.MonthOf(end) : null,
            }))], ct);
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task CopyResultsAsync(bool hidesDiagnosis, IReadOnlyList<(Guid IepId, AnonymousIep Copy)> plans, CancellationToken ct)
    {
        var copies = plans.ToDictionary(p => p.IepId, p => p.Copy.Id);
        Guid[] ids = [.. copies.Keys];
        db.AnonymousIeps.AddRange(plans.Select(p => p.Copy));

        var goals = (await db.Goals.Where(g => ids.Contains(g.IepId)).Select(g => new { g.Id, g.IepId, g.DomainId, g.SubjectId }).ToListAsync(ct))
            .ToDictionary(g => g.Id, g => new AnonymousGoal { AnonymousIepId = copies[g.IepId], DomainId = g.DomainId, SubjectId = g.SubjectId });
        db.AnonymousGoals.AddRange(goals.Values);

        var objectives = (await db.Objectives.AsNoTracking().Where(o => ids.Contains(o.IepId)).ToListAsync(ct)).Where(o => !o.IsPending)
            .ToDictionary(o => o.Id, o => new AnonymousObjective
            {
                AnonymousGoalId = goals[o.GoalId].Id,
                CatalogObjectiveId = hidesDiagnosis ? null : o.CatalogObjectiveId,
                Status = o.Status,
                MeasurementType = o.MeasurementType,
                Baseline = o.Baseline,
                Target = o.Target,
                MinimumAttempts = o.MinimumAttempts,
                MasterySessions = o.MasterySessions,
                MasteryConsecutive = o.MasteryConsecutive,
            });
        db.AnonymousObjectives.AddRange(objectives.Values);

        var results = await db.SessionResults
            .Join(db.Sessions.Where(s => s.Status == SessionStatus.Complete), r => r.SessionId, s => s.Id, (r, s) => new { Result = r, Session = s })
            .Join(db.SessionServices.Where(x => ids.Contains(x.IepId)), x => x.Session.SessionServiceId, s => s.Id, (x, s) => new { x.Result, x.Session.HeldDate, s.ServiceId })
            .AsNoTracking().ToListAsync(ct);
        db.AnonymousSessionResults.AddRange(results.Where(r => objectives.ContainsKey(r.Result.ObjectiveId)).Select(r => new AnonymousSessionResult
        {
            AnonymousObjectiveId = objectives[r.Result.ObjectiveId].Id,
            ServiceId = r.ServiceId,
            Month = r.HeldDate is { } day ? AnonymousIep.MonthOf(day) : null,
            Score = r.Result.Score,
            Quantity = r.Result.Quantity,
            Correct = r.Result.Correct,
            Attempts = r.Result.Attempts,
            HelpGiven = r.Result.HelpGiven,
            IsFollowUpCheck = r.Result.CheckOfMastery is not null,
        }));
    }

    /// <summary>The others of a group that one of these can have been held with keep that somebody was there, and nothing of who. Without it their files could be shown
    /// to a guardian.</summary>
    private async Task LeaveDoubtAsync(IQueryable<Guid> sessions, DateTimeOffset at, CancellationToken ct)
    {
        DateOnly today = BranchDateReads.LatestDate(at);
        IQueryable<Session> gone = db.Sessions.Where(g => sessions.Contains(g.Id) && (g.PlannedDate <= today || g.RecordedBy != null)
            && !(g.Status == SessionStatus.NotHeld && g.NotHeldBy != null));
        await db.Sessions.Where(s => !sessions.Contains(s.Id) && gone.Any(g =>
                g.GroupId != null && (g.GroupId == s.GroupId || g.GroupId == s.FormerGroupId)
                || g.FormerGroupId != null && (g.FormerGroupId == s.GroupId || g.FormerGroupId == s.FormerGroupId)))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.HadErasedPartner, true), ct);
    }

    /// <summary>What the database does not take along with an IEP goes before it.</summary>
    /// <param name="at">When the student is erased.</param>
    private async Task DeleteAsync(Guid student, DateTimeOffset at, CancellationToken ct)
    {
        IQueryable<Guid> ieps = IepsOf(student);
        IQueryable<Guid> sessions = SessionsOf(student);
        await db.ClassScheduleChanges.Where(c => c.StudentId == student || sessions.Contains(c.SessionId!.Value)).ExecuteDeleteAsync(ct);
        await db.SessionResults.Where(r => sessions.Contains(r.SessionId)).ExecuteDeleteAsync(ct);
        await db.SessionChanges.Where(c => sessions.Contains(c.SessionId)).ExecuteDeleteAsync(ct);
        await db.SessionAnswers.Where(a => sessions.Contains(a.SessionId)).ExecuteDeleteAsync(ct);
        await db.SessionFileRemovals.Where(r => sessions.Contains(r.SessionId)).ExecuteDeleteAsync(ct);
        await db.SessionFileOpenings.Where(o => o.StudentId == student).ExecuteDeleteAsync(ct);
        await db.SessionFiles.Where(f => sessions.Contains(f.SessionId)).ExecuteDeleteAsync(ct);
        await LeaveDoubtAsync(sessions, at, ct);
        await db.Sessions.Where(s => sessions.Contains(s.Id)).ExecuteDeleteAsync(ct);
        await db.SessionServices.Where(s => ieps.Contains(s.IepId)).ExecuteDeleteAsync(ct);
        await db.Set<ClassTimetableOpening>().Where(o => db.ClassTimetables.Any(f => f.Id == o.FileId && ieps.Contains(f.IepId))).ExecuteDeleteAsync(ct);
        await db.ClassTimetables.Where(f => ieps.Contains(f.IepId)).ExecuteDeleteAsync(ct);
        await db.Set<MeetingCopyOpening>().Where(o => db.MeetingCopies.Any(f => f.Id == o.FileId && ieps.Contains(f.IepId))).ExecuteDeleteAsync(ct);
        await db.MeetingCopies.Where(f => ieps.Contains(f.IepId)).ExecuteDeleteAsync(ct);
        await db.Set<ReviewFileOpening>().Where(o => db.ReviewFiles.Any(f => f.Id == o.FileId && ieps.Contains(f.IepId))).ExecuteDeleteAsync(ct);
        await db.ReviewFiles.Where(f => ieps.Contains(f.IepId)).ExecuteDeleteAsync(ct);
        // Their comments and notes go with them, and name the objectives of the IEP.
        await db.ReportOpenings.Where(o => db.ProgressReports.Any(r => r.Id == o.ReportId && ieps.Contains(r.IepId))).ExecuteDeleteAsync(ct);
        await db.ProgressReports.Where(r => ieps.Contains(r.IepId)).ExecuteDeleteAsync(ct);
        // Its decisions name the goals of the IEP.
        await db.Reviews.Where(r => ieps.Contains(r.IepId)).ExecuteDeleteAsync(ct);
        await db.Printings.Where(p => ieps.Contains(p.IepId)).ExecuteDeleteAsync(ct);

        // An IEP names the one it was prepared from, and its objectives those they go on with. So the last one goes first.
        IQueryable<IndividualPlan> last = db.Ieps.Where(i => i.StudentId == student && !db.Ieps.Any(next => next.PreparedFromId == i.Id));
        while (await last.ExecuteDeleteAsync(ct) > 0)
        {
        }

        await db.Deletions.Where(d => d.StudentId == student).ExecuteDeleteAsync(ct);
    }
}
