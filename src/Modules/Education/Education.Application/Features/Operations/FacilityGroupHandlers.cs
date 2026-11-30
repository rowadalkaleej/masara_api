using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Definitions;
using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Configuration.Contracts.Settings;
using Education.Contracts;
using Education.Contracts.Operations;
using Education.Domain;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Operations;

// ------------------------------------------------------------------ facilities

internal sealed class ListFacilitiesHandler(EducationDbContext db, IScopeContext scope) : IQueryHandler<ListFacilitiesQuery, PageResponse<FacilityItem>>
{
    public async Task<Result<PageResponse<FacilityItem>>> HandleAsync(ListFacilitiesQuery query, CancellationToken ct = default)
    {
        IReadOnlySet<Guid> visible = await scope.GetAccessibleBranchIdsAsync(EducationPermissions.FacilitiesView, ct);
        Guid[] branches = [.. visible.Where(b => query.BranchId is null || b == query.BranchId)];
        IQueryable<Facility> rows = db.Facilities.AsNoTracking().Where(f => f.CompanyId == scope.CompanyId && branches.Contains(f.BranchId));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string pattern = $"%{Like(query.Search)}%";
            rows = rows.Where(f => EF.Functions.ILike(f.Code, pattern) || EF.Functions.ILike(f.NameAr, pattern) || EF.Functions.ILike(f.NameEn, pattern));
        }

        if (query.Status is { } s && Enum.TryParse(s, true, out FacilityStatus status))
        {
            rows = rows.Where(f => f.Status == status);
        }

        if (query.FacilityTypeId is { } type)
        {
            rows = rows.Where(f => f.FacilityTypeId == type);
        }

        (int page, int size) = PageResponse<FacilityItem>.Normalize(query.Page, query.PageSize);
        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<FacilityItem>.Empty(page, size, total);
        }

        List<Facility> items = await rows.OrderBy(f => f.BranchId).ThenBy(f => f.Code).Skip(skip).Take(size).ToListAsync(ct);
        return new PageResponse<FacilityItem>(
            [.. items.Select(f => new FacilityItem(f.Id, f.BranchId, f.Code, f.NameAr, f.NameEn, f.FacilityTypeId, f.Capacity, f.Building, f.Floor, f.Room,
                f.Status.ToString(), f.UnavailableUntil))],
            page, size, total);
    }

    internal static string Like(string value) => value.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}

internal sealed class GetFacilityHandler(EducationDbContext db) : IQueryHandler<GetFacilityQuery, FacilityDetails>
{
    public async Task<Result<FacilityDetails>> HandleAsync(GetFacilityQuery query, CancellationToken ct = default) =>
        await db.Facilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == query.Id && f.BranchId == query.BranchId, ct) is { } facility
            ? await FacilityWrites.DetailsAsync(db, facility, ct)
            : EducationErrors.FacilityNotFound;
}

internal sealed class CreateFacilityHandler(EducationDbContext db, IScopeContext scope, IDefinitionDirectory directory, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateFacilityCommand, FacilityDetails>
{
    public async Task<Result<FacilityDetails>> HandleAsync(CreateFacilityCommand command, CancellationToken ct = default)
    {
        string code = ReferenceDefinition.NormalizeCode(command.Input.Code ?? string.Empty);
        if (!FacilityWrites.CodePattern.IsMatch(code))
        {
            return new ValidationError([new("code", "education.facilities.code_invalid", "2 to 30 characters: A–Z, 0–9, '-' or '_'.")]);
        }

        if (await db.Facilities.AnyAsync(f => f.BranchId == command.BranchId && f.Code == code, ct))
        {
            return EducationErrors.FacilityCodeTaken;
        }

        var facility = Facility.Create(scope.CompanyId, command.BranchId, code, clock.GetUtcNow(), user.UserId);
        return await FacilityWrites.ApplyAsync(db, directory, facility, command.Input, isNew: true, ct);
    }
}

internal sealed class UpdateFacilityHandler(EducationDbContext db, IDefinitionDirectory directory) : ICommandHandler<UpdateFacilityCommand, FacilityDetails>
{
    public async Task<Result<FacilityDetails>> HandleAsync(UpdateFacilityCommand command, CancellationToken ct = default)
    {
        if (await db.Facilities.FirstOrDefaultAsync(f => f.Id == command.Id && f.BranchId == command.BranchId, ct) is not { } facility)
        {
            return EducationErrors.FacilityNotFound;
        }

        return command.ExpectedVersion is { } v && v != facility.Version
            ? ConcurrencyErrors.Conflict
            : await FacilityWrites.ApplyAsync(db, directory, facility, command.Input, isNew: false, ct);
    }
}

internal sealed class SetFacilityStatusHandler(EducationDbContext db) : ICommandHandler<SetFacilityStatusCommand, FacilityDetails>
{
    public async Task<Result<FacilityDetails>> HandleAsync(SetFacilityStatusCommand command, CancellationToken ct = default)
    {
        if (await db.Facilities.FirstOrDefaultAsync(f => f.Id == command.Id && f.BranchId == command.BranchId, ct) is not { } facility)
        {
            return EducationErrors.FacilityNotFound;
        }

        if (!Enum.TryParse(command.Status, true, out FacilityStatus status))
        {
            return new ValidationError([new("status", "validation.invalid", "Active, Unavailable or Inactive.")]);
        }

        if (status == FacilityStatus.Unavailable)
        {
            if (command.UnavailableFrom is null)
            {
                return new ValidationError([new("unavailableFrom", "validation.required", "This field is required.")]);
            }

            if (command.UnavailableUntil is { } until && until < command.UnavailableFrom)
            {
                return new ValidationError([new("unavailableUntil", "validation.out_of_range", "Must not be before the start.")]);
            }
        }

        facility.SetStatus(status, command.UnavailableFrom, command.UnavailableUntil, command.ReasonAr, command.ReasonEn);
        await db.SaveChangesAsync(ct);
        return await FacilityWrites.DetailsAsync(db, facility, ct);
    }
}

/// <summary>A facility whose unavailability has ended is active again (FR-EDU-081), recorded as the system.</summary>
internal sealed class FacilityAvailabilityJob(EducationDbContext db, TimeProvider clock) : IPeriodicJob
{
    public string Name => "education.facility-availability";

    public async Task RunAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        List<Facility> ended = await db.Facilities
            .Where(f => f.Status == FacilityStatus.Unavailable && f.UnavailableUntil != null && f.UnavailableUntil < today).ToListAsync(ct);
        foreach (Facility facility in ended)
        {
            facility.SetStatus(FacilityStatus.Active, null, null, null, null);
        }

        if (ended.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}

internal static class FacilityWrites
{
    public static readonly System.Text.RegularExpressions.Regex CodePattern = new("^[A-Z0-9_-]{2,30}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static async Task<Result<FacilityDetails>> ApplyAsync(
        EducationDbContext db, IDefinitionDirectory directory, Facility facility, FacilityInput input, bool isNew, CancellationToken ct)
    {
        List<FieldError> errors = [];
        Names(errors, input.NameAr, input.NameEn);
        if (input.Capacity is not { } capacity || capacity is < 1 or > 500)
        {
            errors.Add(new("capacity", input.Capacity is null ? "validation.required" : "validation.out_of_range", "1 to 500."));
        }

        foreach ((string field, string? value) in new[] { ("building", input.Building), ("floor", input.Floor), ("room", input.Room) })
        {
            if (value is { Length: > Facility.LocationMaxLength })
            {
                errors.Add(new(field, "validation.too_long", "At most 50 characters."));
            }
        }

        foreach ((string field, string? value) in new[]
                 {
                     ("accessibilityNotesAr", input.AccessibilityNotesAr), ("accessibilityNotesEn", input.AccessibilityNotesEn),
                     ("equipmentAr", input.EquipmentAr), ("equipmentEn", input.EquipmentEn),
                     ("descriptionAr", input.DescriptionAr), ("descriptionEn", input.DescriptionEn),
                 })
        {
            if (value is { Length: > Facility.TextMaxLength })
            {
                errors.Add(new(field, "validation.too_long", "At most 2000 characters."));
            }
        }

        AccessibilityFeatures features = AccessibilityFeatures.None;
        foreach (string feature in input.AccessibilityFeatures ?? [])
        {
            if (Enum.TryParse(feature, true, out AccessibilityFeatures f) && f != AccessibilityFeatures.None && Enum.IsDefined(f))
            {
                features |= f;
            }
            else
            {
                errors.Add(new("accessibilityFeatures", "validation.invalid", $"Unknown feature '{feature}'."));
            }
        }

        if (input.FacilityTypeId is not { } typeId)
        {
            errors.Add(new("facilityTypeId", "validation.required", "This field is required."));
        }
        else if (await directory.GetAsync(typeId, ct) is not { Type: EducationDefinitions.FacilityType } type)
        {
            errors.Add(new("facilityTypeId", "validation.reference_not_found", "Choose a facility type."));
        }
        else if (!type.IsEffectivelyActive && (isNew || facility.FacilityTypeId != typeId))
        {
            errors.Add(new("facilityTypeId", "validation.reference_inactive", "The facility type is inactive."));
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        string ar = ListFacilitiesHandler.Like(input.NameAr!);
        string en = ListFacilitiesHandler.Like(input.NameEn!);
        if (await db.Facilities.AnyAsync(f => f.BranchId == facility.BranchId && f.Id != facility.Id
                && (EF.Functions.ILike(f.NameAr, ar) || EF.Functions.ILike(f.NameEn, en)), ct))
        {
            return EducationErrors.FacilityNameTaken;
        }

        facility.Set(new FacilityContent(input.NameAr!, input.NameEn!, input.FacilityTypeId!.Value, input.Capacity!.Value, input.Building,
            input.Floor, input.Room, features, input.AccessibilityNotesAr, input.AccessibilityNotesEn, input.EquipmentAr, input.EquipmentEn,
            input.DescriptionAr, input.DescriptionEn));
        if (isNew)
        {
            db.Facilities.Add(facility);
        }

        await db.SaveChangesAsync(ct);
        return await DetailsAsync(db, facility, ct);
    }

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

    public static async Task<FacilityDetails> DetailsAsync(EducationDbContext db, Facility f, CancellationToken ct) => new(
        f.Id, f.BranchId, f.Code, f.NameAr, f.NameEn, f.FacilityTypeId, f.Capacity, f.Building, f.Floor, f.Room,
        [.. Enum.GetValues<AccessibilityFeatures>().Where(x => x != AccessibilityFeatures.None && f.AccessibilityFeatures.HasFlag(x)).Select(x => x.ToString())],
        f.AccessibilityNotesAr, f.AccessibilityNotesEn, f.EquipmentAr, f.EquipmentEn, f.DescriptionAr, f.DescriptionEn, f.Status.ToString(),
        f.UnavailableFrom, f.UnavailableUntil, f.UnavailableReasonAr, f.UnavailableReasonEn,
        await db.Groups.CountAsync(g => g.DefaultFacilityId == f.Id && g.Status != GroupStatus.Closed, ct), f.CreatedAt, f.Version);
}

// ------------------------------------------------------------------ groups

internal sealed class ListGroupsHandler(EducationDbContext db, IScopeContext scope) : IQueryHandler<ListGroupsQuery, PageResponse<GroupItem>>
{
    public async Task<Result<PageResponse<GroupItem>>> HandleAsync(ListGroupsQuery query, CancellationToken ct = default)
    {
        IReadOnlySet<Guid> visible = await scope.GetAccessibleBranchIdsAsync(EducationPermissions.GroupsView, ct);
        Guid[] branches = [.. visible.Where(b => query.BranchId is null || b == query.BranchId)];
        IQueryable<Group> rows = db.Groups.AsNoTracking().Where(g => g.CompanyId == scope.CompanyId && branches.Contains(g.BranchId));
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
            string pattern = $"%{ListFacilitiesHandler.Like(query.Search)}%";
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
            [.. items.Select(g => new GroupItem(g.Id, g.BranchId, g.AcademicYearId, g.Code, g.NameAr, g.NameEn, g.GroupTypeId, g.ProgramId,
                g.StageId, g.GradeId, g.Capacity, g.DefaultFacilityId, g.Status.ToString()))],
            page, size, total);
    }
}

internal sealed class GetGroupHandler(EducationDbContext db) : IQueryHandler<GetGroupQuery, GroupDetails>
{
    public async Task<Result<GroupDetails>> HandleAsync(GetGroupQuery query, CancellationToken ct = default) =>
        await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == query.Id && g.BranchId == query.BranchId, ct) is { } group
            ? GroupWrites.Details(group, [])
            : EducationErrors.GroupNotFound;
}

internal sealed class CreateGroupHandler(
    EducationDbContext db, IScopeContext scope, IDefinitionDirectory directory, ISettingsReader settings, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateGroupCommand, GroupDetails>
{
    public async Task<Result<GroupDetails>> HandleAsync(CreateGroupCommand command, CancellationToken ct = default)
    {
        GroupInput input = command.Input;
        string code = ReferenceDefinition.NormalizeCode(input.Code ?? string.Empty);
        if (!FacilityWrites.CodePattern.IsMatch(code))
        {
            return new ValidationError([new("code", "education.groups.code_invalid", "2 to 30 characters: A–Z, 0–9, '-' or '_'.")]);
        }

        if (input.AcademicYearId is not { } yearId)
        {
            return new ValidationError([new("academicYearId", "validation.required", "This field is required.")]);
        }

        if (await GroupWrites.YearBlockedAsync(db, scope.CompanyId, command.BranchId, yearId, ct) is { } blocked)
        {
            return blocked;
        }

        if (await db.Groups.AnyAsync(g => g.BranchId == command.BranchId && g.AcademicYearId == yearId && g.Code == code, ct))
        {
            return EducationErrors.GroupCodeTaken;
        }

        int capacity = input.Capacity
            ?? await settings.GetEffectiveAsync<int>(EducationSettings.GroupDefaultCapacity, SettingScope.ForBranch(scope.CompanyId, command.BranchId), ct);
        var group = Group.Create(scope.CompanyId, command.BranchId, yearId, code, clock.GetUtcNow(), user.UserId);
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
internal sealed class SetGroupStatusHandler(EducationDbContext db, IScopeContext scope) : ICommandHandler<SetGroupStatusCommand, GroupDetails>
{
    public async Task<Result<GroupDetails>> HandleAsync(SetGroupStatusCommand command, CancellationToken ct = default)
    {
        if (await db.Groups.FirstOrDefaultAsync(g => g.Id == command.Id && g.BranchId == command.BranchId, ct) is not { } group)
        {
            return EducationErrors.GroupNotFound;
        }

        if (!Enum.TryParse(command.Status, true, out GroupStatus status))
        {
            return new ValidationError([new("status", "validation.invalid", "Planned, Active or Closed.")]);
        }

        if (group.Status == GroupStatus.Closed && status != GroupStatus.Closed
            && await GroupWrites.YearBlockedAsync(db, scope.CompanyId, group.BranchId, group.AcademicYearId, ct) is { } blocked)
        {
            return blocked;
        }

        group.SetStatus(status);
        await db.SaveChangesAsync(ct);
        return GroupWrites.Details(group, []);
    }
}

/// <summary>Copies groups into another year of the same branch (FR-EDU-095). A group is skipped, by code, when the
/// target year already has its code or name, or when its program, stage or grade is no longer offered for that year
/// or is inactive (the rules a new group must meet). A default facility that is now inactive is not carried over.</summary>
internal sealed class CopyGroupsHandler(EducationDbContext db, IScopeContext scope, IDefinitionDirectory directory, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CopyGroupsCommand, CopyGroupsResult>
{
    public async Task<Result<CopyGroupsResult>> HandleAsync(CopyGroupsCommand command, CancellationToken ct = default)
    {
        Guid targetYear = command.TargetAcademicYearId;
        if (await GroupWrites.YearBlockedAsync(db, scope.CompanyId, command.BranchId, targetYear, ct) is { } blocked)
        {
            return blocked;
        }

        Guid[] ids = [.. command.GroupIds.Distinct()];
        List<Group> sources = await db.Groups.AsNoTracking().Where(g => g.BranchId == command.BranchId && ids.Contains(g.Id)).ToListAsync(ct);
        var existing = await db.Groups.AsNoTracking().Where(g => g.BranchId == command.BranchId && g.AcademicYearId == targetYear)
            .Select(g => new { g.Code, g.NameAr, g.NameEn }).ToListAsync(ct);
        HashSet<string> codes = [.. existing.Select(g => g.Code)];
        HashSet<string> names = new(existing.SelectMany(g => new[] { g.NameAr, g.NameEn }), StringComparer.OrdinalIgnoreCase);

        Guid[] refs = [.. sources.SelectMany(g => new[] { (Guid?)g.GroupTypeId, g.ProgramId, g.StageId, g.GradeId }).OfType<Guid>().Distinct()];
        HashSet<Guid> active = [.. (await directory.GetManyAsync(refs, ct)).Where(d => d.IsEffectivelyActive).Select(d => d.Id)];
        Guid[] facilityIds = [.. sources.Select(g => g.DefaultFacilityId).OfType<Guid>().Distinct()];
        HashSet<Guid> usableFacilities = [.. await db.Facilities.AsNoTracking()
            .Where(f => facilityIds.Contains(f.Id) && f.BranchId == command.BranchId && f.Status != FacilityStatus.Inactive)
            .Select(f => f.Id).ToListAsync(ct)];

        List<Guid> created = [];
        List<string> skipped = [];
        foreach (Group source in sources.OrderBy(s => s.Code))
        {
            if (codes.Contains(source.Code) || names.Contains(source.NameAr) || names.Contains(source.NameEn)
                || !await CanCopyAsync(source, active, targetYear, ct))
            {
                skipped.Add(source.Code);
                continue;
            }

            codes.Add(source.Code);
            names.Add(source.NameAr);
            names.Add(source.NameEn);
            Guid? facility = source.DefaultFacilityId is { } f && usableFacilities.Contains(f) ? f : null;
            var copy = Group.Create(scope.CompanyId, command.BranchId, targetYear, source.Code, clock.GetUtcNow(), user.UserId);
            copy.Set(new GroupContent(source.NameAr, source.NameEn, source.GroupTypeId, source.ProgramId, source.StageId, source.GradeId,
                source.AgeMinMonths, source.AgeMaxMonths, source.Capacity, facility, source.DescriptionAr, source.DescriptionEn), source.Domains);
            db.Groups.Add(copy);
            foreach (Guid domain in JsonSerializer.Deserialize<Guid[]>(source.Domains) ?? [])
            {
                db.DefinitionLinks.Add(DefinitionLink.Create(copy.Id, GroupWrites.SourceType, GroupWrites.DomainsLink, domain, EducationDefinitions.CatalogDomain));
            }

            created.Add(copy.Id);
        }

        await db.SaveChangesAsync(ct);
        return new CopyGroupsResult(created, skipped);
    }

    private async Task<bool> CanCopyAsync(Group source, HashSet<Guid> active, Guid targetYear, CancellationToken ct)
    {
        if (!active.Contains(source.GroupTypeId))
        {
            return false;
        }

        foreach ((OfferingKind kind, Guid? id) in new[] { (OfferingKind.Program, source.ProgramId), (OfferingKind.Stage, source.StageId), (OfferingKind.Grade, source.GradeId) })
        {
            if (id is { } value && (!active.Contains(value) || !await Offerings.IsOfferedAsync(db, source.BranchId, kind, value, targetYear, ct)))
            {
                return false;
            }
        }

        return true;
    }
}

internal static class GroupWrites
{
    public const string SourceType = "education.group";
    public const string DomainsLink = "domains";

    /// <summary>Groups are created or reopened only in a year the branch has not closed, of a company year that is
    /// planned or active (FR-EDU-004, FR-EDU-006).</summary>
    public static async Task<Error?> YearBlockedAsync(EducationDbContext db, Guid companyId, Guid branchId, Guid yearId, CancellationToken ct)
    {
        AcademicYear? year = await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId && y.CompanyId == companyId, ct);
        if (year is null)
        {
            return EducationErrors.YearNotFound;
        }

        BranchYearStatus? branchStatus = await db.BranchYears.AsNoTracking()
            .Where(b => b.BranchId == branchId && b.AcademicYearId == yearId).Select(b => (BranchYearStatus?)b.Status).FirstOrDefaultAsync(ct);
        return branchStatus == BranchYearStatus.Closed || year.Status is AcademicYearStatus.Completed or AcademicYearStatus.Archived
            ? EducationErrors.GroupYearClosed
            : null;
    }

    public static async Task<Result<GroupDetails>> ApplyAsync(
        EducationDbContext db, IDefinitionDirectory directory, Group group, GroupInput input, bool isNew, CancellationToken ct)
    {
        List<FieldError> errors = [];
        FacilityWrites.Names(errors, input.NameAr, input.NameEn);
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

        if (input.GroupTypeId is null)
        {
            errors.Add(new("groupTypeId", "validation.required", "This field is required."));
        }

        Guid[] domainIds = [.. (input.DomainIds ?? []).Distinct().Order()];
        Guid[] refs = [.. new[] { input.GroupTypeId, input.ProgramId, input.StageId, input.GradeId }.Where(i => i is not null).Select(i => i!.Value), .. domainIds];
        IReadOnlyList<DefinitionSummary> found = await directory.GetManyAsync(refs, ct);
        HashSet<Guid> currentDomains = isNew ? [] : [.. JsonSerializer.Deserialize<Guid[]>(group.Domains) ?? []];
        Check(errors, found, "groupTypeId", input.GroupTypeId, EducationDefinitions.GroupType, isNew || group.GroupTypeId != input.GroupTypeId);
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

        foreach ((OfferingKind kind, Guid? id, Guid? before) in new[]
                 {
                     (OfferingKind.Program, input.ProgramId, isNew ? null : group.ProgramId),
                     (OfferingKind.Stage, input.StageId, isNew ? null : group.StageId),
                     (OfferingKind.Grade, input.GradeId, isNew ? null : group.GradeId),
                 })
        {
            if (id is { } value && value != before && !await Offerings.IsOfferedAsync(db, group.BranchId, kind, value, group.AcademicYearId, ct))
            {
                return EducationErrors.GroupNotOffered.WithExtension("kind", kind.ToString());
            }
        }

        List<string> warnings = [];
        if (input.DefaultFacilityId is { } facilityId)
        {
            Facility? facility = await db.Facilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == facilityId && f.BranchId == group.BranchId, ct);
            if (facility is null || facility.Status == FacilityStatus.Inactive && (isNew || group.DefaultFacilityId != facilityId))
            {
                return EducationErrors.GroupFacilityInvalid;
            }

            if (facility.Capacity < input.Capacity)
            {
                warnings.Add("education.groups.facility_capacity_below");
            }
        }

        string ar = ListFacilitiesHandler.Like(input.NameAr!);
        string en = ListFacilitiesHandler.Like(input.NameEn!);
        if (await db.Groups.AnyAsync(g => g.BranchId == group.BranchId && g.AcademicYearId == group.AcademicYearId && g.Id != group.Id
                && (EF.Functions.ILike(g.NameAr, ar) || EF.Functions.ILike(g.NameEn, en)), ct))
        {
            return EducationErrors.GroupNameTaken;
        }

        group.Set(new GroupContent(input.NameAr!, input.NameEn!, input.GroupTypeId!.Value, input.ProgramId, input.StageId, input.GradeId,
            input.AgeMinMonths, input.AgeMaxMonths, input.Capacity!.Value, input.DefaultFacilityId, input.DescriptionAr, input.DescriptionEn),
            JsonSerializer.Serialize(domainIds));
        if (isNew)
        {
            db.Groups.Add(group);
        }

        List<DefinitionLink> links = isNew ? [] : await db.DefinitionLinks.Where(l => l.SourceId == group.Id && l.Name == DomainsLink).ToListAsync(ct);
        db.DefinitionLinks.RemoveRange(links.Where(l => !domainIds.Contains(l.TargetId)));
        foreach (Guid domain in domainIds.Where(d => links.All(l => l.TargetId != d)))
        {
            db.DefinitionLinks.Add(DefinitionLink.Create(group.Id, SourceType, DomainsLink, domain, EducationDefinitions.CatalogDomain));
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
            g.Id, g.BranchId, g.AcademicYearId, g.Code, g.NameAr, g.NameEn, g.GroupTypeId, g.ProgramId, g.StageId, g.GradeId,
            JsonSerializer.Deserialize<Guid[]>(g.Domains) ?? [], g.AgeMinMonths, g.AgeMaxMonths, g.Capacity, g.DefaultFacilityId,
            g.DescriptionAr, g.DescriptionEn, g.Status.ToString(), warnings, g.CreatedAt, g.Version);
}
