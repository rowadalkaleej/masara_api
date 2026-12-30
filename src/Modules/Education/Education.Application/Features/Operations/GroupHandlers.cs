using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Definitions;
using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using BuildingBlocks.Validation;
using Configuration.Contracts.Settings;
using Education.Contracts;
using Education.Contracts.Operations;
using Education.Domain;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Education.Infrastructure.Persistence;
using FluentValidation;
using Identity.Contracts;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Operations;

/// <summary>Text helpers the group handlers share.</summary>
internal static class GroupText
{
    public static readonly System.Text.RegularExpressions.Regex CodePattern = new("^[A-Z0-9_-]{2,30}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    internal static string Like(string value) => value.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    public static void Names(List<FieldError> errors, string? nameAr, string? nameEn)
    {
        foreach ((string field, string? value) in new[] { ("nameAr", nameAr), ("nameEn", nameEn) })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new(field, "validation.required", "This field is required."));
            }
            else if (value.Trim().Length > 200)
            {
                errors.Add(new(field, "validation.too_long", "At most 200 characters."));
            }
        }
    }
}

// ------------------------------------------------------------------ groups

internal sealed class ListGroupsHandler(EducationDbContext db, IScopeContext scope) : IQueryHandler<ListGroupsQuery, PageResponse<GroupItem>>
{
    public async Task<Result<PageResponse<GroupItem>>> HandleAsync(ListGroupsQuery query, CancellationToken ct = default)
    {
        IReadOnlySet<Guid> visible = await scope.GetAccessibleBranchIdsAsync(EducationPermissions.GroupsView, ct);
        Guid[] branches = [.. visible.Where(b => query.BranchId is null || b == query.BranchId)];
        IQueryable<Group> rows = db.Groups.AsNoTracking().Where(g => branches.Contains(g.BranchId));
        if (query.AcademicYearId is { } year)
        {
            rows = rows.Where(g => g.AcademicYearId == year);
        }

        if (query.Status is { } s && Enum.TryParse(s, true, out GroupStatus status))
        {
            rows = rows.Where(g => g.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string pattern = $"%{GroupText.Like(query.Search)}%";
            rows = rows.Where(g => EF.Functions.ILike(g.Code, pattern) || EF.Functions.ILike(g.NameAr, pattern) || EF.Functions.ILike(g.NameEn, pattern));
        }

        (int page, int size) = PageResponse<GroupItem>.Normalize(query.Page, query.PageSize);
        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<GroupItem>.Empty(page, size, total);
        }

        List<Group> items = await rows.OrderBy(g => g.BranchId).ThenBy(g => g.Code).Skip(skip).Take(size).ToListAsync(ct);
        return new PageResponse<GroupItem>(
            [.. items.Select(g => new GroupItem(g.Id, g.BranchId, g.AcademicYearId, g.Code, g.NameAr, g.NameEn, g.ProgramId,
                g.StageId, g.GradeId, g.Capacity, g.Status.ToString()))],
            page, size, total);
    }
}

internal sealed class NameGroupsHandler(EducationDbContext db, IScopeContext scope) : IQueryHandler<NameGroupsQuery, IReadOnlyList<GroupName>>
{
    public async Task<Result<IReadOnlyList<GroupName>>> HandleAsync(NameGroupsQuery query, CancellationToken ct = default)
    {
        Guid[] ids = [.. query.Ids.Distinct()];
        Guid[] branches = [.. await scope.GetAccessibleBranchIdsAsync(EducationPermissions.GroupsView, ct)];
        return await db.Groups.AsNoTracking().Where(g => ids.Contains(g.Id) && branches.Contains(g.BranchId))
            .Select(g => new GroupName(g.Id, g.NameAr, g.NameEn)).ToListAsync(ct);
    }
}

internal sealed class NameGroupsValidator : AbstractValidator<NameGroupsQuery>
{
    public NameGroupsValidator() => RuleFor(q => q.Ids).AtMostIds();
}

internal sealed class GetGroupHandler(EducationDbContext db) : IQueryHandler<GetGroupQuery, GroupDetails>
{
    public async Task<Result<GroupDetails>> HandleAsync(GetGroupQuery query, CancellationToken ct = default) =>
        await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == query.Id && g.BranchId == query.BranchId, ct) is { } group
            ? GroupWrites.Details(group, [])
            : EducationErrors.GroupNotFound;
}

internal sealed class ListGroupHistoryHandler(EducationDbContext db, IScopeContext scope, IVisibleUsers users, ILinkedGuardians guardians)
    : IQueryHandler<ListGroupHistoryQuery, PageResponse<AuditEntry>>
{
    public async Task<Result<PageResponse<AuditEntry>>> HandleAsync(ListGroupHistoryQuery query, CancellationToken ct = default) =>
        await db.Groups.Where(g => g.Id == query.GroupId).Select(g => (Guid?)g.BranchId).FirstOrDefaultAsync(ct) is { } branch
        && await scope.CanAccessBranchAsync(branch, EducationPermissions.GroupsView, ct)
        && await scope.CanAccessBranchAsync(branch, AuditPermissions.View, ct)
            ? await db.AuditOf<Group>(query.GroupId).ToHistoryAsync(query.Page, query.PageSize, ct).HidingActorsAsync(
                async (ids, token) => await users.AmongAsync(branch, ids, await guardians.AmongAsync(ids, token), token), ct)
            : EducationErrors.GroupNotFound;
}

internal sealed class CreateGroupHandler(
    EducationDbContext db, IDefinitionDirectory directory, ISettingsReader settings, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateGroupCommand, GroupDetails>
{
    public async Task<Result<GroupDetails>> HandleAsync(CreateGroupCommand command, CancellationToken ct = default)
    {
        GroupInput input = command.Input;
        string code = EducationDefinition.NormalizeCode(input.Code ?? string.Empty);
        if (!GroupText.CodePattern.IsMatch(code))
        {
            return new ValidationError([new("code", "education.groups.code_invalid", "2 to 30 characters: A–Z, 0–9, '-' or '_'.")]);
        }

        if (input.AcademicYearId is not { } yearId)
        {
            return new ValidationError([new("academicYearId", "validation.required", "This field is required.")]);
        }

        await db.KeepYearAsync(yearId, ct);
        if (await GroupWrites.YearBlockedAsync(db, yearId, ct) is { } blocked)
        {
            return blocked;
        }

        if (await db.Groups.AnyAsync(g => g.BranchId == command.BranchId && g.AcademicYearId == yearId && g.Code == code, ct))
        {
            return EducationErrors.GroupCodeTaken;
        }

        int capacity = input.Capacity
            ?? await settings.GetEffectiveAsync<int>(EducationSettings.GroupDefaultCapacity, SettingScope.ForBranch(command.BranchId), ct);
        var group = Group.Create(command.BranchId, yearId, code, clock.GetUtcNow(), user.UserId);
        return await GroupWrites.ApplyAsync(db, directory, group, input with { Capacity = capacity }, isNew: true, ct);
    }
}

internal sealed class UpdateGroupHandler(EducationDbContext db, IDefinitionDirectory directory) : ICommandHandler<UpdateGroupCommand, GroupDetails>
{
    public async Task<Result<GroupDetails>> HandleAsync(UpdateGroupCommand command, CancellationToken ct = default)
    {
        if (await db.Groups.FirstOrDefaultAsync(g => g.Id == command.Id && g.BranchId == command.BranchId, ct) is not { } group)
        {
            return EducationErrors.GroupNotFound;
        }

        return command.ExpectedVersion is { } v && v != group.Version
            ? ConcurrencyErrors.Conflict
            : await GroupWrites.ApplyAsync(db, directory, group, command.Input, isNew: false, ct);
    }
}

/// <summary>Planned → Active → Closed; a closed group reopens only while its branch year is open (FR-EDU-093).</summary>
internal sealed class SetGroupStatusHandler(EducationDbContext db) : ICommandHandler<SetGroupStatusCommand, GroupDetails>
{
    public async Task<Result<GroupDetails>> HandleAsync(SetGroupStatusCommand command, CancellationToken ct = default)
    {
        // Only the year, which never changes, is read before the lock.
        if (await db.Groups.Where(g => g.Id == command.Id && g.BranchId == command.BranchId)
                .Select(g => (Guid?)g.AcademicYearId).FirstOrDefaultAsync(ct) is not { } yearId)
        {
            return EducationErrors.GroupNotFound;
        }

        await db.KeepYearAsync(yearId, ct);
        if (await db.Groups.FirstOrDefaultAsync(g => g.Id == command.Id && g.BranchId == command.BranchId, ct) is not { } group)
        {
            return EducationErrors.GroupNotFound;
        }

        if (!Enum.TryParse(command.Status, true, out GroupStatus status))
        {
            return new ValidationError([new("status", "validation.invalid", "Planned, Active or Closed.")]);
        }

        if (group.Status == GroupStatus.Closed && status != GroupStatus.Closed
            && await GroupWrites.YearBlockedAsync(db, yearId, ct) is { } blocked)
        {
            return blocked;
        }

        group.SetStatus(status);
        await db.SaveChangesAsync(ct);
        return GroupWrites.Details(group, []);
    }
}

/// <summary>Copies groups into another year of the same branch (FR-EDU-095). A group is skipped, by code, when the
/// target year already has its code or name, or when its program, stage or grade is inactive (the rules a new
/// group must meet).</summary>
internal sealed class CopyGroupsHandler(EducationDbContext db, IDefinitionDirectory directory, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CopyGroupsCommand, CopyGroupsResult>
{
    public async Task<Result<CopyGroupsResult>> HandleAsync(CopyGroupsCommand command, CancellationToken ct = default)
    {
        Guid targetYear = command.TargetAcademicYearId;
        await db.KeepYearAsync(targetYear, ct);
        if (await GroupWrites.YearBlockedAsync(db, targetYear, ct) is { } blocked)
        {
            return blocked;
        }

        Guid[] ids = [.. command.GroupIds.Distinct()];
        List<Group> sources = await db.Groups.AsNoTracking().Where(g => g.BranchId == command.BranchId && ids.Contains(g.Id)).ToListAsync(ct);
        var existing = await db.Groups.AsNoTracking().Where(g => g.BranchId == command.BranchId && g.AcademicYearId == targetYear)
            .Select(g => new { g.Code, g.NameAr, g.NameEn }).ToListAsync(ct);
        HashSet<string> codes = [.. existing.Select(g => g.Code)];
        HashSet<string> names = new(existing.SelectMany(g => new[] { g.NameAr, g.NameEn }), StringComparer.OrdinalIgnoreCase);

        Guid[] refs = [.. sources.SelectMany(g => new[] { g.ProgramId, g.StageId, g.GradeId }).OfType<Guid>().Distinct()];
        HashSet<Guid> active = [.. (await directory.GetManyAsync(refs, ct)).Where(d => d.IsEffectivelyActive).Select(d => d.Id)];

        List<Guid> created = [];
        List<string> skipped = [];
        foreach (Group source in sources.OrderBy(s => s.Code))
        {
            if (codes.Contains(source.Code) || names.Contains(source.NameAr) || names.Contains(source.NameEn)
                || !CanCopy(source, active))
            {
                skipped.Add(source.Code);
                continue;
            }

            codes.Add(source.Code);
            names.Add(source.NameAr);
            names.Add(source.NameEn);
            var copy = Group.Create(command.BranchId, targetYear, source.Code, clock.GetUtcNow(), user.UserId);
            copy.Set(new GroupContent(source.NameAr, source.NameEn, source.ProgramId, source.StageId, source.GradeId,
                source.AgeMinMonths, source.AgeMaxMonths, source.Capacity, source.DescriptionAr, source.DescriptionEn), source.Domains);
            db.Groups.Add(copy);
            foreach (Guid domain in JsonSerializer.Deserialize<Guid[]>(source.Domains) ?? [])
            {
                db.GroupDomains.Add(new GroupDomain { GroupId = copy.Id, DomainId = domain });
            }

            created.Add(copy.Id);
        }

        await db.SaveChangesAsync(ct);
        return new CopyGroupsResult(created, skipped);
    }

    /// <summary>The group's program, stage and grade are still active (global definitions: every branch uses them).</summary>
    private static bool CanCopy(Group source, HashSet<Guid> active) =>
        new[] { source.ProgramId, source.StageId, source.GradeId }.All(id => id is not { } value || active.Contains(value));
}

internal static class GroupWrites
{
    /// <summary>Groups are created or reopened only in a year that is planned or active (FR-EDU-004, FR-EDU-006); a
    /// completed year is closed for every branch (one calendar).</summary>
    public static async Task<Error?> YearBlockedAsync(EducationDbContext db, Guid yearId, CancellationToken ct)
    {
        AcademicYear? year = await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId, ct);
        if (year is null)
        {
            return EducationErrors.YearNotFound;
        }

        return year.Status is AcademicYearStatus.Completed or AcademicYearStatus.Archived ? EducationErrors.GroupYearClosed : null;
    }

    public static async Task<Result<GroupDetails>> ApplyAsync(
        EducationDbContext db, IDefinitionDirectory directory, Group group, GroupInput input, bool isNew, CancellationToken ct)
    {
        List<FieldError> errors = [];
        GroupText.Names(errors, input.NameAr, input.NameEn);
        if (input.Capacity is not { } capacity || capacity is < 1 or > 100)
        {
            errors.Add(new("capacity", input.Capacity is null ? "validation.required" : "validation.out_of_range", "1 to 100."));
        }

        if (input.AgeMinMonths is < 0 or > 360 || input.AgeMaxMonths is < 0 or > 360
            || input.AgeMinMonths is { } min && input.AgeMaxMonths is { } max && min > max)
        {
            errors.Add(new("ageMaxMonths", "validation.out_of_range", "Ages are 0 to 360 months, the minimum not above the maximum."));
        }

        foreach ((string field, string? value) in new[] { ("descriptionAr", input.DescriptionAr), ("descriptionEn", input.DescriptionEn) })
        {
            if (value is { Length: > 2000 })
            {
                errors.Add(new(field, "validation.too_long", "At most 2000 characters."));
            }
        }

        Guid[] domainIds = [.. (input.DomainIds ?? []).Distinct().Order()];
        Guid[] refs = [.. new[] { input.ProgramId, input.StageId, input.GradeId }.Where(i => i is not null).Select(i => i!.Value), .. domainIds];
        IReadOnlyList<DefinitionSummary> found = await directory.GetManyAsync(refs, ct);
        HashSet<Guid> currentDomains = isNew ? [] : [.. JsonSerializer.Deserialize<Guid[]>(group.Domains) ?? []];
        Check(errors, found, "programId", input.ProgramId, EducationDefinitions.Program, isNew || group.ProgramId != input.ProgramId);
        Check(errors, found, "stageId", input.StageId, EducationDefinitions.Stage, isNew || group.StageId != input.StageId);
        Check(errors, found, "gradeId", input.GradeId, EducationDefinitions.Grade, isNew || group.GradeId != input.GradeId);
        foreach (Guid domain in domainIds)
        {
            Check(errors, found, "domainIds", domain, EducationDefinitions.CatalogDomain, !currentDomains.Contains(domain));
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        List<string> warnings = [];

        string ar = GroupText.Like(input.NameAr!);
        string en = GroupText.Like(input.NameEn!);
        if (await db.Groups.AnyAsync(g => g.BranchId == group.BranchId && g.AcademicYearId == group.AcademicYearId && g.Id != group.Id
                && (EF.Functions.ILike(g.NameAr, ar) || EF.Functions.ILike(g.NameEn, en)), ct))
        {
            return EducationErrors.GroupNameTaken;
        }

        group.Set(new GroupContent(input.NameAr!, input.NameEn!, input.ProgramId, input.StageId, input.GradeId,
            input.AgeMinMonths, input.AgeMaxMonths, input.Capacity!.Value, input.DescriptionAr, input.DescriptionEn),
            JsonSerializer.Serialize(domainIds));
        if (isNew)
        {
            db.Groups.Add(group);
        }

        List<GroupDomain> links = isNew ? [] : await db.GroupDomains.Where(l => l.GroupId == group.Id).ToListAsync(ct);
        db.GroupDomains.RemoveRange(links.Where(l => !domainIds.Contains(l.DomainId)));
        foreach (Guid domain in domainIds.Where(d => links.All(l => l.DomainId != d)))
        {
            db.GroupDomains.Add(new GroupDomain { GroupId = group.Id, DomainId = domain });
        }

        await db.SaveChangesAsync(ct);
        return Details(group, warnings);
    }

    private static void Check(List<FieldError> errors, IReadOnlyList<DefinitionSummary> found, string field, Guid? id, string type, bool isNewReference)
    {
        if (id is not { } value)
        {
            return;
        }

        DefinitionSummary? summary = found.FirstOrDefault(f => f.Id == value);
        if (summary is null || summary.Type != type)
        {
            errors.Add(new(field, "validation.reference_not_found", "The referenced definition does not exist."));
        }
        else if (isNewReference && !summary.IsEffectivelyActive)
        {
            errors.Add(new(field, "validation.reference_inactive", "The referenced definition is inactive."));
        }
    }

    public static GroupDetails Details(Group g, IReadOnlyList<string> warnings) =>
        new(
            g.Id, g.BranchId, g.AcademicYearId, g.Code, g.NameAr, g.NameEn, g.ProgramId, g.StageId, g.GradeId,
            JsonSerializer.Deserialize<Guid[]>(g.Domains) ?? [], g.AgeMinMonths, g.AgeMaxMonths, g.Capacity,
            g.DescriptionAr, g.DescriptionEn, g.Status.ToString(), warnings, g.CreatedAt, g.Version);
}
