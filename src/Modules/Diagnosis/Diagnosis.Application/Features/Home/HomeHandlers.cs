using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Configuration.Contracts.Settings;
using Diagnosis.Application.Features.Lookups;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Home;
using Diagnosis.Contracts.Records;
using Diagnosis.Domain;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Home;

/// <summary>
/// The Diagnosis part of the home page (role dashboards A4): the caller's own sections, evaluations waiting for their
/// decision, suspected diagnoses to verify, re-evaluations and reports due, and evaluation counts per branch. Each
/// list keeps only students for which <see cref="DiagnosisAccess"/> gives the caller the right the task needs.
/// </summary>
internal sealed class GetDiagnosisHomeHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IScopeContext scope, IStudentDirectory students, LookupReads lookups,
    ISettingsReader settings, TimeProvider clock)
    : IQueryHandler<GetDiagnosisHomeQuery, DiagnosisHome>
{
    private const int Limit = 50;

    public async Task<Result<DiagnosisHome>> HandleAsync(GetDiagnosisHomeQuery query, CancellationToken ct = default)
    {
        Guid? me = access.UserId;
        var mine = me is { } user
            ? await db.Sections.AsNoTracking()
                .Where(s => s.AssigneeId == user && s.Status != SectionStatus.Submitted
                    && db.Evaluations.Any(e => e.Id == s.EvaluationId && e.Status == EvaluationStatus.InProgress))
                .GroupBy(s => s.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct)
            : [];

        int? careTeam = null;
        if (me is { } u && await db.CareTeam.AnyAsync(m => m.UserId == u, ct))
        {
            careTeam = await db.CareTeam.AsNoTracking().Where(m => m.UserId == u).Select(m => m.StudentId).Distinct().CountAsync(ct);
        }

        IReadOnlySet<Guid> approveBranches = await scope.GetAccessibleBranchIdsAsync(DiagnosisPermissions.EvaluationsApprove, ct);
        IReadOnlySet<Guid> verifyBranches = await scope.GetAccessibleBranchIdsAsync(DiagnosisPermissions.RecordsVerify, ct);
        IReadOnlySet<Guid> fullView = await scope.GetAccessibleBranchIdsAsync(DiagnosisPermissions.RecordsView, ct);
        IReadOnlySet<Guid> viewBranches = fullView
            .Union(await scope.GetAccessibleBranchIdsAsync(DiagnosisPermissions.RecordsViewAssigned, ct)).ToHashSet();

        // Branch-wide counts only for those who see every student of the branch, never for an assigned-only view.
        IReadOnlySet<Guid> evaluationBranches = (await scope.GetAccessibleBranchIdsAsync(DiagnosisPermissions.EvaluationsView, ct))
            .Union(await scope.GetAccessibleBranchIdsAsync(DiagnosisPermissions.EvaluationsManage, ct))
            .Union(approveBranches).Where(fullView.Contains).ToHashSet();

        List<HomeEvaluationToDecide> toDecide = await ToDecideAsync([.. approveBranches], ct);
        List<HomeSuspectedDiagnosis> suspected = await SuspectedAsync([.. verifyBranches], ct);
        List<HomeDueRecord> due = await DueAsync([.. viewBranches], ct);

        Guid[] evalIn = [.. evaluationBranches];
        List<HomeBranchEvaluations> branches = evalIn.Length == 0 ? [] : [.. (await db.Evaluations.AsNoTracking()
                .Where(e => evalIn.Contains(e.BranchId) && (e.Status == EvaluationStatus.InProgress || e.Status == EvaluationStatus.Submitted))
                .GroupBy(e => new { e.BranchId, e.Status }).Select(g => new { g.Key.BranchId, g.Key.Status, Count = g.Count() })
                .ToListAsync(ct))
            .GroupBy(x => x.BranchId)
            .Select(g => new HomeBranchEvaluations(g.Key, g.Where(x => x.Status == EvaluationStatus.InProgress).Sum(x => x.Count),
                g.Where(x => x.Status == EvaluationStatus.Submitted).Sum(x => x.Count)))
            .OrderBy(b => b.BranchId)];

        return new DiagnosisHome(
            mine.Where(m => m.Status == SectionStatus.Open).Sum(m => m.Count),
            mine.Where(m => m.Status == SectionStatus.Returned).Sum(m => m.Count),
            careTeam, toDecide, suspected, due, branches);
    }

    private async Task<List<HomeEvaluationToDecide>> ToDecideAsync(Guid[] branchIds, CancellationToken ct)
    {
        if (branchIds.Length == 0)
        {
            return [];
        }

        var rows = await db.Evaluations.AsNoTracking()
            .Where(e => e.Status == EvaluationStatus.Submitted && branchIds.Contains(e.BranchId))
            .OrderBy(e => e.SubmittedAt).Take(200)
            .Select(e => new { e.Id, e.StudentId, e.TypeId, e.SubmittedAt, e.StartedAt, Weak = db.Items.Count(i => i.EvaluationId == e.Id && i.IsActive && i.IsWeak) })
            .ToListAsync(ct);
        Dictionary<Guid, StudentSummary> people = await PeopleAsync(rows.Select(r => r.StudentId), ct);
        Dictionary<Guid, EvaluationType> types = await lookups.TypesAsync(ct);
        List<HomeEvaluationToDecide> list = [];
        foreach (var r in rows.Where(r => people.ContainsKey(r.StudentId)))
        {
            StudentSummary s = people[r.StudentId];
            if ((await access.RightsAsync(s.Id, s.BranchId, ct)).CanApprove)
            {
                list.Add(new HomeEvaluationToDecide(r.Id, Student(s), types[r.TypeId].NameAr, types[r.TypeId].NameEn, r.Weak, r.SubmittedAt ?? r.StartedAt));
            }

            if (list.Count == Limit)
            {
                break;
            }
        }

        return list;
    }

    private async Task<List<HomeSuspectedDiagnosis>> SuspectedAsync(Guid[] branchIds, CancellationToken ct)
    {
        if (branchIds.Length == 0)
        {
            return [];
        }

        var rows = await (
                from r in db.StudentDiagnoses.AsNoTracking()
                join d in db.Diagnoses.AsNoTracking() on r.DiagnosisId equals d.Id
                where r.Status == DiagnosisStatus.Suspected && branchIds.Contains(r.BranchId)
                orderby r.CreatedAt
                select new { r.Id, r.StudentId, d.NameAr, d.NameEn, r.CreatedAt })
            .Take(200).ToListAsync(ct);
        Dictionary<Guid, StudentSummary> people = await PeopleAsync(rows.Select(r => r.StudentId), ct);
        List<HomeSuspectedDiagnosis> list = [];
        foreach (var r in rows.Where(r => people.ContainsKey(r.StudentId)))
        {
            StudentSummary s = people[r.StudentId];
            if ((await access.RightsAsync(s.Id, s.BranchId, ct)).CanVerify)
            {
                list.Add(new HomeSuspectedDiagnosis(r.Id, Student(s), r.NameAr, r.NameEn, r.CreatedAt));
            }

            if (list.Count == Limit)
            {
                break;
            }
        }

        return list;
    }

    /// <summary>Confirmed diagnoses due for re-evaluation or with a report expiring within each branch's reminder days.</summary>
    private async Task<List<HomeDueRecord>> DueAsync(Guid[] branchIds, CancellationToken ct)
    {
        if (branchIds.Length == 0)
        {
            return [];
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        int widest = 0;
        Dictionary<Guid, int> days = [];
        foreach (Guid branchId in branchIds.Order())
        {
            days[branchId] = await settings.GetEffectiveAsync<int>(DiagnosisSettings.ReminderDays, SettingScope.ForBranch(branchId), ct);
            widest = Math.Max(widest, days[branchId]);
        }

        DateOnly furthest = today.AddDays(widest);
        var rows = await (
                from r in db.StudentDiagnoses.AsNoTracking()
                join d in db.Diagnoses.AsNoTracking() on r.DiagnosisId equals d.Id
                where r.Status == DiagnosisStatus.Confirmed && branchIds.Contains(r.BranchId)
                    && (r.ReevaluateOn != null && r.ReevaluateOn <= furthest || r.ReportValidUntil != null && r.ReportValidUntil <= furthest)
                select new { r.Id, r.StudentId, r.BranchId, d.NameAr, d.NameEn, r.ReevaluateOn, r.ReportValidUntil })
            .Take(500).ToListAsync(ct);
        Dictionary<Guid, StudentSummary> people = await PeopleAsync(rows.Select(r => r.StudentId), ct);
        List<HomeDueRecord> list = [];
        foreach (var r in rows.Where(r => people.ContainsKey(r.StudentId)))
        {
            DateOnly limit = today.AddDays(days.GetValueOrDefault(r.BranchId, widest));
            bool reevaluate = r.ReevaluateOn is { } on && on <= limit;
            bool expires = r.ReportValidUntil is { } until && until <= limit;
            if (!reevaluate && !expires)
            {
                continue;
            }

            StudentSummary s = people[r.StudentId];
            if (!(await access.RightsAsync(s.Id, s.BranchId, ct)).CanView)
            {
                continue;
            }

            DateOnly dueOn = reevaluate && expires ? (r.ReevaluateOn!.Value < r.ReportValidUntil!.Value ? r.ReevaluateOn.Value : r.ReportValidUntil.Value)
                : reevaluate ? r.ReevaluateOn!.Value : r.ReportValidUntil!.Value;
            list.Add(new HomeDueRecord(r.Id, Student(s), r.NameAr, r.NameEn, dueOn, !reevaluate || expires && r.ReportValidUntil == dueOn));
        }

        return [.. list.OrderBy(x => x.DueOn).Take(Limit)];
    }

    private async Task<Dictionary<Guid, StudentSummary>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        Guid[] distinct = [.. ids.Distinct()];
        return distinct.Length == 0 ? [] : (await students.GetAsync(distinct, ct)).ToDictionary(s => s.Id);
    }

    private static HomeStudent Student(StudentSummary s) => new(s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, s.BranchId);
}
