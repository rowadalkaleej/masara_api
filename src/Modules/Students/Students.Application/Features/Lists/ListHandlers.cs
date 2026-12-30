using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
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

internal sealed class NameListEntriesHandler(StudentsDbContext db) : IQueryHandler<NameListEntriesQuery, IReadOnlyList<ListEntryName>>
{
    public async Task<Result<IReadOnlyList<ListEntryName>>> HandleAsync(NameListEntriesQuery query, CancellationToken ct = default) =>
        await db.Nationalities.AsNoTracking().Where(n => query.Ids.Contains(n.Id)).Select(n => new { n.Id, n.NameAr, n.NameEn })
            .Concat(db.EducationLevels.AsNoTracking().Where(l => query.Ids.Contains(l.Id)).Select(l => new { l.Id, l.NameAr, l.NameEn }))
            .Select(e => new ListEntryName(e.Id, e.NameAr, e.NameEn)).ToListAsync(ct);
}

internal sealed class NameListEntriesValidator : AbstractValidator<NameListEntriesQuery>
{
    public NameListEntriesValidator() => RuleFor(q => q.Ids).AtMostIds();
}
