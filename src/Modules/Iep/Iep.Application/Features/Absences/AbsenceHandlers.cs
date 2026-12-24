using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Education.Contracts;
using Identity.Contracts.Users;
using Iep.Contracts.Absences;
using Iep.Domain;
using Iep.Domain.Absences;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Absences;

internal sealed class ListAbsencesHandler(IepDbContext db, IUserDirectory users) : IQueryHandler<ListAbsencesQuery, IReadOnlyList<AbsenceItem>>
{
    public async Task<Result<IReadOnlyList<AbsenceItem>>> HandleAsync(ListAbsencesQuery query, CancellationToken ct = default)
    {
        List<TeacherAbsence> rows = await db.TeacherAbsences.AsNoTracking()
            .Where(a => a.BranchId == query.BranchId && (query.TeacherId == null || a.TeacherId == query.TeacherId)
                && (query.From == null || a.EndDate >= query.From) && (query.To == null || a.StartDate <= query.To))
            .OrderBy(a => a.StartDate).ThenBy(a => a.Id)
            .ToListAsync(ct);
        var names = (await users.GetManyAsync(rows.Select(a => a.TeacherId), ct)).ToDictionary(u => u.Id);
        return rows.Select(a => AbsenceMapping.Item(a, names.GetValueOrDefault(a.TeacherId))).ToList();
    }
}

/// <summary>A teacher of the branch is who Education says one is: a holder of <c>education.teaching.assignable</c>
/// there.</summary>
internal sealed class ListAbsenceTeachersHandler(IUserDirectory users) : IQueryHandler<ListAbsenceTeachersQuery, PageResponse<AbsenceTeacher>>
{
    public async Task<Result<PageResponse<AbsenceTeacher>>> HandleAsync(ListAbsenceTeachersQuery query, CancellationToken ct = default)
    {
        PageResponse<UserSummary> found = await users.SearchBranchHoldersAsync(
            query.BranchId, EducationPermissions.TeachingAssignable, query.Search, query.Page, query.PageSize, ct);
        return new PageResponse<AbsenceTeacher>(
            [.. found.Items.Select(u => new AbsenceTeacher(u.Id, u.FullName, u.FullNameEn))], found.Page, found.PageSize, found.TotalCount);
    }
}

internal sealed class MarkTeacherAbsentHandler(IepDbContext db, IUserDirectory users, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<MarkTeacherAbsentCommand, AbsenceItem>
{
    public async Task<Result<AbsenceItem>> HandleAsync(MarkTeacherAbsentCommand command, CancellationToken ct = default)
    {
        if (command.StartDate is not { } start)
        {
            return new ValidationError([new("startDate", "validation.required", "This field is required.")]);
        }

        DateOnly end = command.EndDate ?? start;
        if (end < start)
        {
            return new ValidationError([new("endDate", "validation.out_of_range", "The end date must not be before the start date.")]);
        }

        if ((await users.FilterBranchHoldersAsync(command.BranchId, EducationPermissions.TeachingAssignable, [command.TeacherId], ct)).Count == 0)
        {
            return IepErrors.NotTeacher;
        }

        var absence = TeacherAbsence.Create(command.BranchId, command.TeacherId, start, end, clock.GetUtcNow(), user.UserId);
        db.TeacherAbsences.Add(absence);
        await db.SaveChangesAsync(ct);
        return AbsenceMapping.Item(absence, await users.GetAsync(command.TeacherId, ct));
    }
}

internal sealed class RemoveAbsenceHandler(IepDbContext db) : ICommandHandler<RemoveAbsenceCommand>
{
    public async Task<Result> HandleAsync(RemoveAbsenceCommand command, CancellationToken ct = default)
    {
        if (await db.TeacherAbsences.FirstOrDefaultAsync(a => a.Id == command.Id && a.BranchId == command.BranchId, ct) is not { } absence)
        {
            return IepErrors.AbsenceNotFound;
        }

        db.TeacherAbsences.Remove(absence);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class AbsenceMapping
{
    public static AbsenceItem Item(TeacherAbsence a, UserSummary? teacher) =>
        new(a.Id, a.TeacherId, teacher?.FullName ?? string.Empty, teacher?.FullNameEn, a.StartDate, a.EndDate);
}
