using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Education.Contracts.Teaching;
using Education.Domain;
using Education.Infrastructure.Persistence;
using FluentValidation;
using Identity.Contracts.Users;
using SharedKernel;

namespace Education.Application.Features.Teaching;

internal sealed class ListSpecialistsHandler(TeacherReads reads, IUserDirectory users) : IQueryHandler<ListSpecialistsQuery, PageResponse<SpecialistItem>>
{
    public async Task<Result<PageResponse<SpecialistItem>>> HandleAsync(ListSpecialistsQuery query, CancellationToken ct = default)
    {
        UserSummary[] found =
        [
            .. (await users.GetManyAsync(await reads.SpecialistsAsync(query.BranchId, null, ct), ct))
                .Where(u => TeacherReads.IsFound(u, query.Search))
                .OrderBy(u => PersonSort.Key(query.Sort, u.FullName, u.FullNameEn), StringComparer.Ordinal).ThenBy(u => u.Id),
        ];
        (int page, int size) = PageResponse<SpecialistItem>.Normalize(query.Page, query.PageSize);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<SpecialistItem>.Empty(page, size, found.Length);
        }

        UserSummary[] shown = [.. found.Skip(skip).Take(size)];
        TeacherReads.Links links = await reads.LinksAsync([.. shown.Select(u => u.Id)], ct);
        return new PageResponse<SpecialistItem>([.. shown.Select(u => Item(u, links))], page, size, found.Length);
    }

    internal static SpecialistItem Item(UserSummary user, TeacherReads.Links links) => new(
        user.Id, user.FullName, user.FullNameEn, user.Email, user.EmployeeCode,
        [.. links.SpecializationsOf(user.Id).OrderBy(s => s.Code, StringComparer.Ordinal)]);
}

internal sealed class ListStaffWithoutSpecializationHandler(TeacherReads reads, IUserDirectory users)
    : IQueryHandler<ListStaffWithoutSpecializationQuery, IReadOnlyList<StaffWithoutSpecialization>>
{
    public async Task<Result<IReadOnlyList<StaffWithoutSpecialization>>> HandleAsync(ListStaffWithoutSpecializationQuery query, CancellationToken ct = default)
    {
        var isSpecialist = (await reads.WithoutSpecializationAsync([query.BranchId], ct)).ToDictionary(s => s.UserId, s => s.IsSpecialist);
        return (await users.GetManyAsync(isSpecialist.Keys, ct))
            .OrderBy(u => u.FullName, StringComparer.Ordinal).ThenBy(u => u.Id)
            .Select(u => new StaffWithoutSpecialization(u.Id, u.FullName, u.FullNameEn, u.EmployeeCode, isSpecialist[u.Id])).ToArray();
    }
}

internal sealed class SetSpecialistSpecializationsValidator : AbstractValidator<SetSpecialistSpecializationsCommand>
{
    /// <summary>An empty list clears the specializations; a missing one is a mistake and must not.</summary>
    public SetSpecialistSpecializationsValidator() => RuleFor(c => c.SpecializationIds).NotNull();
}

internal sealed class SetSpecialistSpecializationsHandler(
    EducationDbContext db, TeacherReads reads, IUserDirectory users, IDefinitionDirectory definitions, TimeProvider clock)
    : ICommandHandler<SetSpecialistSpecializationsCommand, SpecialistItem>
{
    public async Task<Result<SpecialistItem>> HandleAsync(SetSpecialistSpecializationsCommand command, CancellationToken ct = default)
    {
        if ((await reads.SpecialistsAsync(command.BranchId, command.UserId, ct)).Length == 0 || await users.GetAsync(command.UserId, ct) is not { } user)
        {
            return EducationErrors.SpecialistNotFound;
        }

        Result<SpecializationRules.Clean> clean = await SpecializationRules.CheckAsync(
            definitions, new TeacherSpecializationInput(null, null, null, command.SpecializationIds), requireBoth: false, ct);
        if (clean.IsFailure)
        {
            return clean.Error;
        }

        await SpecializationRules.ApplyProfessionalAsync(db, user.Id, clean.Value!, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return ListSpecialistsHandler.Item(user, await reads.LinksAsync([user.Id], ct));
    }
}
