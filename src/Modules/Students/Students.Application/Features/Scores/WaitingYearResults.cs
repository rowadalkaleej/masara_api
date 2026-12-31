using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Enrolments;
using Students.Contracts;
using Students.Contracts.Scores;
using Students.Domain;
using Students.Domain.Enrolments;
using Students.Domain.Scores;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Scores;

/// <summary>The year results that wait for approval, for the list of them and for the home page, so that both say the same.</summary>
internal sealed class WaitingYearResultReads(StudentsDbContext db, IEducationDirectory education)
{
    /// <summary>Year results of any year that are saved and not approved, by the group where that year ended: they are in its list. The enrolment that a result
    /// was saved from can be older than a transfer, so all of the student's year are read, of these results alone.</summary>
    public async Task<IReadOnlyList<WaitingYearResults>> InAsync(IReadOnlyCollection<Guid> branchIds, CancellationToken ct)
    {
        if (branchIds.Count == 0)
        {
            return [];
        }

        List<Enrolment> ofDrafts = await (
                from r in db.YearResults.AsNoTracking()
                where r.Status == ScoreStatus.Draft
                    && db.Enrolments.Any(e => e.StudentId == r.StudentId && e.AcademicYearId == r.AcademicYearId && branchIds.Contains(e.BranchId))
                join e in db.Enrolments.AsNoTracking() on new { r.StudentId, r.AcademicYearId } equals new { e.StudentId, e.AcademicYearId }
                select e)
            .ToListAsync(ct);
        List<(Guid Year, Guid Branch, Guid Group, int Count)> counts = [.. ofDrafts.GroupBy(e => (e.StudentId, e.AcademicYearId)).Select(g => g.LastOfYear())
            .Where(e => branchIds.Contains(e.BranchId))
            .CountBy(e => (e.AcademicYearId, e.BranchId, e.GroupId)).Select(c => (c.Key.AcademicYearId, c.Key.BranchId, c.Key.GroupId, c.Value))];
        if (counts.Count == 0)
        {
            return [];
        }

        var years = (await education.GetYearsAsync(counts.Select(c => c.Year), ct)).ToDictionary(y => y.Id);
        var groups = (await education.GetGroupsAsync(counts.Select(c => c.Group), ct)).ToDictionary(g => g.Id);
        return [.. counts.Select(c => (c.Year, c.Branch, c.Group, c.Count, OfYear: years.GetValueOrDefault(c.Year), OfGroup: groups.GetValueOrDefault(c.Group)))
            .OrderByDescending(c => c.OfYear?.StartDate).ThenBy(c => c.Branch).ThenBy(c => c.OfGroup?.Code, StringComparer.Ordinal)
            .Select(c => new WaitingYearResults(c.Year, c.OfYear?.NameAr ?? "—", c.OfYear?.NameEn ?? "—", c.Branch, c.Group,
                c.OfGroup?.NameAr ?? "—", c.OfGroup?.NameEn ?? "—", c.Count))];
    }
}

internal sealed class ListWaitingYearResultsHandler(IScopeContext scope, WaitingYearResultReads waiting)
    : IQueryHandler<ListWaitingYearResultsQuery, IReadOnlyList<WaitingYearResults>>
{
    public async Task<Result<IReadOnlyList<WaitingYearResults>>> HandleAsync(ListWaitingYearResultsQuery query, CancellationToken ct = default)
    {
        IReadOnlySet<Guid> approving = await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.ResultsApprove, ct);
        return approving.Count == 0 ? StudentsErrors.ScoresNotAllowed : Result.Success(await waiting.InAsync(approving, ct));
    }
}
