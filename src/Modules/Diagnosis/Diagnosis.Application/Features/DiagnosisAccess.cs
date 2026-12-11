using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;
using P = Diagnosis.Contracts.DiagnosisPermissions;

namespace Diagnosis.Application.Features;

/// <summary>A student as the Diagnosis module sees it: its current branch (DX19) and the caller's rights there.</summary>
internal sealed record StudentScope(Guid StudentId, Guid BranchId, string StudentNumber, string NameAr, string? NameEn, StudentDiagnosisRights Rights);

/// <summary>
/// The one place for the Diagnosis access rules (plan A4, evaluation.md R12). A caller sees a student with
/// <c>records.view</c> in the student's branch, or with <c>records.view_assigned</c> when on the student's care team
/// this year or teaching the student this term. Outside that the student does not exist for the caller (404). Without
/// <c>records.view</c>, <c>records.manage</c> or <c>attachments.view</c> the view is limited (names, status, severity).
/// </summary>
internal sealed class DiagnosisAccess(DiagnosisDbContext db, IScopeContext scope, ICurrentUser currentUser, IStudentDirectory students)
{
    public Guid? UserId => currentUser.UserId;

    /// <summary>The student and the caller's rights, or null when the caller may not see it.</summary>
    public async Task<StudentScope?> StudentAsync(Guid studentId, CancellationToken ct)
    {
        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return null;
        }

        StudentDiagnosisRights rights = await RightsAsync(student.Id, student.BranchId, ct);
        return rights.CanView ? new StudentScope(student.Id, student.BranchId, student.StudentNumber, student.FullNameAr, student.FullNameEn, rights) : null;
    }

    private readonly Dictionary<Guid, IReadOnlySet<string>> heldByBranch = [];
    private readonly Dictionary<Guid, IReadOnlySet<Guid>> taught = [];

    public async Task<StudentDiagnosisRights> RightsAsync(Guid studentId, Guid branchId, CancellationToken ct)
    {
        IReadOnlySet<string> held = await HeldAsync(branchId, ct);
        bool full = held.Contains(P.RecordsView);
        bool assigned = !full && held.Contains(P.RecordsViewAssigned) && await IsAssignedAsync(studentId, branchId, ct);
        bool canView = full || assigned;
        bool Has(string p) => canView && held.Contains(p);
        bool limited = !(full || held.Contains(P.RecordsManage) || held.Contains(P.AttachmentsView));
        return new StudentDiagnosisRights(
            canView, limited, Has(P.RecordsManage), Has(P.RecordsSuggest) || Has(P.RecordsManage), Has(P.RecordsVerify), Has(P.AttachmentsView),
            Has(P.CareTeamManage), Has(P.EvaluationsView) || Has(P.EvaluationsManage) || Has(P.EvaluationsApprove), Has(P.EvaluationsManage),
            Has(P.EvaluationsFill), Has(P.EvaluationsApprove));
    }

    /// <summary>On the care team this year (any year still running) or taught this term.</summary>
    public async Task<bool> IsAssignedAsync(Guid studentId, Guid branchId, CancellationToken ct)
    {
        if (currentUser.UserId is not { } user)
        {
            return false;
        }

        if (await students.GetCurrentEnrolmentAsync(studentId, ct) is { } enrolment
            && await db.CareTeam.AnyAsync(m => m.StudentId == studentId && m.UserId == user && m.AcademicYearId == enrolment.AcademicYearId, ct))
        {
            return true;
        }

        if (!taught.TryGetValue(branchId, out IReadOnlySet<Guid>? ids))
        {
            ids = (await students.GetTaughtStudentIdsAsync(user, branchId, ct)).ToHashSet();
            taught[branchId] = ids;
        }

        return ids.Contains(studentId);
    }

    /// <summary>The Diagnosis permissions the caller holds in the branch.</summary>
    public async Task<IReadOnlySet<string>> HeldAsync(Guid branchId, CancellationToken ct)
    {
        // Kept for the request: lists ask for many students of the same branch.
        if (heldByBranch.TryGetValue(branchId, out IReadOnlySet<string>? cached))
        {
            return cached;
        }

        HashSet<string> held = [];
        foreach (PermissionDefinition? permission in P.All.Where(p => p.MinimumLevel == BuildingBlocks.PermissionLevel.Branch))
        {
            if (await scope.CanAccessBranchAsync(branchId, permission.Code, ct))
            {
                held.Add(permission.Code);
            }
        }

        heldByBranch[branchId] = held;
        return held;
    }

    public Task<bool> HoldsDefinitionsManageAsync(CancellationToken ct) => scope.HoldsOrganizationWideAsync(P.DefinitionsManage, ct);

    public Task<bool> HoldsOrganizationWideAsync(string permission, CancellationToken ct) => scope.HoldsOrganizationWideAsync(permission, ct);
}
