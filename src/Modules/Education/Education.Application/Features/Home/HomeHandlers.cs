using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Education.Contracts;
using Education.Contracts.Home;
using Education.Domain.Operations;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Home;

/// <summary>Group and teacher counts per branch for the home page (role dashboards A3).</summary>
internal sealed class GetEducationHomeHandler(EducationDbContext db, IScopeContext scope, IEducationDirectory directory)
    : IQueryHandler<GetEducationHomeQuery, EducationHome>
{
    public async Task<Result<EducationHome>> HandleAsync(GetEducationHomeQuery query, CancellationToken ct = default)
    {
        Guid? yearId = await directory.GetCurrentYearAsync(ct);
        IReadOnlySet<Guid> groupBranches = await scope.GetAccessibleBranchIdsAsync(EducationPermissions.GroupsView, ct);
        IReadOnlySet<Guid> teacherBranches = await scope.GetAccessibleBranchIdsAsync(EducationPermissions.TeachersView, ct);
        if (yearId is not { } year || groupBranches.Count + teacherBranches.Count == 0)
        {
            return new EducationHome(yearId, []);
        }

        Guid[] g = [.. groupBranches];
        Dictionary<Guid, int> groups = await db.Groups.AsNoTracking()
            .Where(x => x.AcademicYearId == year && x.Status != GroupStatus.Closed && g.Contains(x.BranchId))
            .GroupBy(x => x.BranchId).Select(x => new { x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        Guid[] t = [.. teacherBranches];
        Dictionary<Guid, int> teachers = await db.TeachingAssignments.AsNoTracking()
            .Where(x => x.AcademicYearId == year && t.Contains(x.BranchId))
            .Select(x => new { x.BranchId, x.UserId }).Distinct()
            .GroupBy(x => x.BranchId).Select(x => new { x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        List<HomeBranchTeaching> branches = [.. groupBranches.Union(teacherBranches).Order().Select(b => new HomeBranchTeaching(
            b, groupBranches.Contains(b) ? groups.GetValueOrDefault(b) : null, teacherBranches.Contains(b) ? teachers.GetValueOrDefault(b) : null))];
        return new EducationHome(year, branches);
    }
}
