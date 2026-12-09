using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts.Lists;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Lists;

internal sealed class ListNationalitiesHandler(StudentsDbContext db) : IQueryHandler<ListNationalitiesQuery, IReadOnlyList<NationalityItem>>
{
    public async Task<Result<IReadOnlyList<NationalityItem>>> HandleAsync(ListNationalitiesQuery query, CancellationToken ct = default) =>
        await db.Nationalities.AsNoTracking().Where(n => n.IsActive).OrderBy(n => n.Sequence)
            .Select(n => new NationalityItem(n.Id, n.Code, n.NameAr, n.NameEn)).ToListAsync(ct);
}

internal sealed class ListEducationLevelsHandler(StudentsDbContext db) : IQueryHandler<ListEducationLevelsQuery, IReadOnlyList<EducationLevelItem>>
{
    public async Task<Result<IReadOnlyList<EducationLevelItem>>> HandleAsync(ListEducationLevelsQuery query, CancellationToken ct = default) =>
        await db.EducationLevels.AsNoTracking().Where(n => n.IsActive).OrderBy(n => n.Sequence)
            .Select(n => new EducationLevelItem(n.Id, n.Code, n.NameAr, n.NameEn)).ToListAsync(ct);
}
