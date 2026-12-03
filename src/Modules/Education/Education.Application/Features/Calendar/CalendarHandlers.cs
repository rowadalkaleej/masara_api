using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Configuration.Contracts.Settings;
using Education.Contracts;
using Education.Contracts.Calendar;
using Education.Domain;
using Education.Domain.Calendar;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Education.Application.Features.Calendar;

internal sealed class ListAcademicYearsHandler(EducationDbContext db, IScopeContext scope)
    : IQueryHandler<ListAcademicYearsQuery, IReadOnlyList<AcademicYearItem>>
{
    public async Task<Result<IReadOnlyList<AcademicYearItem>>> HandleAsync(ListAcademicYearsQuery query, CancellationToken ct = default)
    {
        var years = await db.AcademicYears.AsNoTracking()
            .Where(y => y.CompanyId == scope.CompanyId && (query.IncludeArchived || y.Status != AcademicYearStatus.Archived))
            .OrderByDescending(y => y.StartDate)
            .Select(y => new
            {
                Year = y,
                Current = db.BranchYears.Count(b => b.AcademicYearId == y.Id && b.Status == BranchYearStatus.Current),
                Closed = db.BranchYears.Count(b => b.AcademicYearId == y.Id && b.Status == BranchYearStatus.Closed),
            })
            .ToListAsync(ct);
        return years.Select(y => new AcademicYearItem(y.Year.Id, y.Year.NameAr, y.Year.NameEn, y.Year.StartDate, y.Year.EndDate,
            y.Year.Status.ToString(), y.Current, y.Closed)).ToList();
    }
}

internal sealed class GetAcademicYearHandler(EducationDbContext db, IScopeContext scope) : IQueryHandler<GetAcademicYearQuery, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(GetAcademicYearQuery query, CancellationToken ct = default) =>
        await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == query.Id && y.CompanyId == scope.CompanyId, ct) is { } year
            ? await CalendarMapping.DetailsAsync(db, year, ct)
            : EducationErrors.YearNotFound;
}

internal sealed class CreateAcademicYearHandler(EducationDbContext db, IScopeContext scope, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateAcademicYearCommand, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(CreateAcademicYearCommand command, CancellationToken ct = default)
    {
        if (CalendarValidation.Year(command.Input) is { } invalid)
        {
            return invalid;
        }

        if (await CalendarValidation.NameTakenAsync(db, scope.CompanyId, null, command.Input, ct))
        {
            return EducationErrors.YearNameTaken;
        }

        var year = AcademicYear.Create(scope.CompanyId, clock.GetUtcNow(), user.UserId);
        year.Set(command.Input.NameAr!, command.Input.NameEn!, command.Input.DescriptionAr, command.Input.DescriptionEn,
            command.Input.StartDate!.Value, command.Input.EndDate!.Value);
        db.AcademicYears.Add(year);
        await db.SaveChangesAsync(ct);
        return await CalendarMapping.DetailsAsync(db, year, ct);
    }
}

internal sealed class UpdateAcademicYearHandler(EducationDbContext db, IScopeContext scope)
    : ICommandHandler<UpdateAcademicYearCommand, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(UpdateAcademicYearCommand command, CancellationToken ct = default)
    {
        if (await db.AcademicYears.FirstOrDefaultAsync(y => y.Id == command.Id && y.CompanyId == scope.CompanyId, ct) is not { } year)
        {
            return EducationErrors.YearNotFound;
        }

        if (command.ExpectedVersion is { } v && v != year.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (year.Status == AcademicYearStatus.Archived)
        {
            return EducationErrors.YearArchived;
        }

        if (CalendarValidation.Year(command.Input) is { } invalid)
        {
            return invalid;
        }

        if (await CalendarValidation.NameTakenAsync(db, scope.CompanyId, year.Id, command.Input, ct))
        {
            return EducationErrors.YearNameTaken;
        }

        DateOnly start = command.Input.StartDate!.Value;
        DateOnly end = command.Input.EndDate!.Value;
        if (await db.AcademicTerms.AnyAsync(t => t.AcademicYearId == year.Id && (t.StartDate < start || t.EndDate > end), ct))
        {
            return EducationErrors.YearTermsOutside;
        }

        year.Set(command.Input.NameAr!, command.Input.NameEn!, command.Input.DescriptionAr, command.Input.DescriptionEn, start, end);
        await db.SaveChangesAsync(ct);
        return await CalendarMapping.DetailsAsync(db, year, ct);
    }
}

/// <summary>Planned → Active → Completed → Archived; Completed → Active reopens (FR-EDU-001 lifecycle).</summary>
internal sealed class ChangeAcademicYearStatusHandler(EducationDbContext db, IScopeContext scope)
    : ICommandHandler<ChangeAcademicYearStatusCommand, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(ChangeAcademicYearStatusCommand command, CancellationToken ct = default)
    {
        if (await db.AcademicYears.FirstOrDefaultAsync(y => y.Id == command.Id && y.CompanyId == scope.CompanyId, ct) is not { } year)
        {
            return EducationErrors.YearNotFound;
        }

        AcademicYearStatus? next = (command.Action.ToUpperInvariant(), year.Status) switch
        {
            ("ACTIVATE", AcademicYearStatus.Planned or AcademicYearStatus.Completed) => AcademicYearStatus.Active,
            ("COMPLETE", AcademicYearStatus.Active) => AcademicYearStatus.Completed,
            ("ARCHIVE", AcademicYearStatus.Completed) => AcademicYearStatus.Archived,
            _ => null,
        };
        if (next is not { } status)
        {
            return EducationErrors.YearTransition;
        }

        if (status == AcademicYearStatus.Completed
            && await db.BranchYears.AnyAsync(b => b.AcademicYearId == year.Id && b.Status == BranchYearStatus.Current, ct))
        {
            return EducationErrors.YearCurrentInBranches;
        }

        year.SetStatus(status);
        await db.SaveChangesAsync(ct);
        return await CalendarMapping.DetailsAsync(db, year, ct);
    }
}

internal sealed class CreateCompanyTermHandler(EducationDbContext db, IScopeContext scope) : ICommandHandler<CreateCompanyTermCommand, TermItem>
{
    public Task<Result<TermItem>> HandleAsync(CreateCompanyTermCommand command, CancellationToken ct = default) =>
        TermWrites.SaveAsync(db, scope.CompanyId, command.AcademicYearId, null, null, command.Input, null, ct);
}

internal sealed class UpdateCompanyTermHandler(EducationDbContext db, IScopeContext scope) : ICommandHandler<UpdateCompanyTermCommand, TermItem>
{
    public async Task<Result<TermItem>> HandleAsync(UpdateCompanyTermCommand command, CancellationToken ct = default) =>
        await db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == command.TermId && t.BranchId == null, ct) is { } term
            ? await TermWrites.SaveAsync(db, scope.CompanyId, term.AcademicYearId, null, term, command.Input, command.ExpectedVersion, ct)
            : EducationErrors.TermNotFound;
}

internal sealed class DeleteCompanyTermHandler(EducationDbContext db, IScopeContext scope) : ICommandHandler<DeleteCompanyTermCommand>
{
    public Task<Result> HandleAsync(DeleteCompanyTermCommand command, CancellationToken ct = default) =>
        TermWrites.DeleteAsync(db, scope.CompanyId, command.TermId, null, ct);
}

internal sealed class CreateBranchTermHandler(EducationDbContext db, IScopeContext scope, ISettingsReader settings)
    : ICommandHandler<CreateBranchTermCommand, TermItem>
{
    public async Task<Result<TermItem>> HandleAsync(CreateBranchTermCommand command, CancellationToken ct = default) =>
        await TermWrites.BranchTermsBlockedAsync(db, settings, scope.CompanyId, command.BranchId, command.AcademicYearId, ct) is { } blocked
            ? blocked
            : await TermWrites.SaveAsync(db, scope.CompanyId, command.AcademicYearId, command.BranchId, null, command.Input, null, ct);
}

internal sealed class UpdateBranchTermHandler(EducationDbContext db, IScopeContext scope, ISettingsReader settings)
    : ICommandHandler<UpdateBranchTermCommand, TermItem>
{
    public async Task<Result<TermItem>> HandleAsync(UpdateBranchTermCommand command, CancellationToken ct = default)
    {
        if (await db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == command.TermId && t.BranchId == command.BranchId, ct) is not { } term)
        {
            return EducationErrors.TermNotFound;
        }

        return await TermWrites.BranchTermsBlockedAsync(db, settings, scope.CompanyId, command.BranchId, term.AcademicYearId, ct) is { } blocked
            ? blocked
            : await TermWrites.SaveAsync(db, scope.CompanyId, term.AcademicYearId, command.BranchId, term, command.Input, command.ExpectedVersion, ct);
    }
}

internal sealed class DeleteBranchTermHandler(EducationDbContext db, IScopeContext scope) : ICommandHandler<DeleteBranchTermCommand>
{
    public Task<Result> HandleAsync(DeleteBranchTermCommand command, CancellationToken ct = default) =>
        TermWrites.DeleteAsync(db, scope.CompanyId, command.TermId, command.BranchId, ct);
}

internal sealed class GetBranchCalendarHandler(EducationDbContext db, IScopeContext scope, ISettingsReader settings)
    : IQueryHandler<GetBranchCalendarQuery, BranchCalendar>
{
    public async Task<Result<BranchCalendar>> HandleAsync(GetBranchCalendarQuery query, CancellationToken ct = default) =>
        await CalendarMapping.BranchCalendarAsync(db, settings, scope.CompanyId, query.BranchId, ct);
}

/// <summary>Starts a company year in the branch (FR-EDU-002/003, D4).</summary>
internal sealed class StartBranchYearHandler(EducationDbContext db, IScopeContext scope, ISettingsReader settings, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<StartBranchYearCommand, BranchCalendar>
{
    public async Task<Result<BranchCalendar>> HandleAsync(StartBranchYearCommand command, CancellationToken ct = default)
    {
        if (await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == command.AcademicYearId && y.CompanyId == scope.CompanyId, ct) is not { } year)
        {
            return EducationErrors.YearNotFound;
        }

        if (year.Status != AcademicYearStatus.Active)
        {
            return EducationErrors.CalendarYearNotActive;
        }

        BranchAcademicYear? row = await db.BranchYears.FirstOrDefaultAsync(b => b.BranchId == command.BranchId && b.AcademicYearId == year.Id, ct);
        if (row?.Status == BranchYearStatus.Closed)
        {
            return EducationErrors.CalendarYearClosed;
        }

        if (row?.Status == BranchYearStatus.Current)
        {
            return await CalendarMapping.BranchCalendarAsync(db, settings, scope.CompanyId, command.BranchId, ct);
        }

        if (await db.BranchYears.FirstOrDefaultAsync(b => b.BranchId == command.BranchId && b.Status == BranchYearStatus.Current, ct) is { } current)
        {
            if (!command.CloseCurrent)
            {
                return EducationErrors.CalendarCurrentExists.WithExtension("currentAcademicYearId", current.AcademicYearId);
            }

            current.Close(clock.GetUtcNow(), user.UserId);
            await db.SaveChangesAsync(ct);
        }

        if (row is null)
        {
            row = BranchAcademicYear.Create(command.BranchId, year.Id);
            db.BranchYears.Add(row);
        }

        row.Start(clock.GetUtcNow(), user.UserId);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return EducationErrors.CalendarCurrentExists;
        }

        return await CalendarMapping.BranchCalendarAsync(db, settings, scope.CompanyId, command.BranchId, ct);
    }
}

internal sealed class CloseBranchYearHandler(EducationDbContext db, IScopeContext scope, ISettingsReader settings, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CloseBranchYearCommand, BranchCalendar>
{
    public async Task<Result<BranchCalendar>> HandleAsync(CloseBranchYearCommand command, CancellationToken ct = default)
    {
        if (await db.BranchYears.FirstOrDefaultAsync(b => b.BranchId == command.BranchId && b.AcademicYearId == command.AcademicYearId, ct) is not { } row)
        {
            return EducationErrors.YearNotFound;
        }

        if (row.Status != BranchYearStatus.Current)
        {
            return EducationErrors.CalendarNotCurrent;
        }

        row.Close(clock.GetUtcNow(), user.UserId);
        await db.SaveChangesAsync(ct);
        return await CalendarMapping.BranchCalendarAsync(db, settings, scope.CompanyId, command.BranchId, ct);
    }
}

internal sealed class ReopenBranchYearHandler(EducationDbContext db, IScopeContext scope, ISettingsReader settings)
    : ICommandHandler<ReopenBranchYearCommand, BranchCalendar>
{
    public async Task<Result<BranchCalendar>> HandleAsync(ReopenBranchYearCommand command, CancellationToken ct = default)
    {
        if (!await scope.HoldsCompanyWideAsync(EducationPermissions.CalendarManage, ct))
        {
            return ScopeErrors.NotFound;
        }

        if (await db.BranchYears.FirstOrDefaultAsync(b => b.BranchId == command.BranchId && b.AcademicYearId == command.AcademicYearId, ct) is not { } row)
        {
            return EducationErrors.YearNotFound;
        }

        if (row.Status != BranchYearStatus.Closed)
        {
            return EducationErrors.CalendarNotClosed;
        }

        if (await db.BranchYears.AnyAsync(b => b.BranchId == command.BranchId && b.Status == BranchYearStatus.Current, ct))
        {
            return EducationErrors.CalendarCurrentExists;
        }

        row.Reopen();
        await db.SaveChangesAsync(ct);
        return await CalendarMapping.BranchCalendarAsync(db, settings, scope.CompanyId, command.BranchId, ct);
    }
}

internal static class CalendarValidation
{
    public static ValidationError? Year(AcademicYearInput input)
    {
        List<FieldError> errors = [];
        Names(errors, input.NameAr, input.NameEn, AcademicYear.NameMaxLength);
        if (input.DescriptionAr is { Length: > 2000 })
        {
            errors.Add(new("descriptionAr", "validation.too_long", "At most 2000 characters."));
        }

        if (input.DescriptionEn is { Length: > 2000 })
        {
            errors.Add(new("descriptionEn", "validation.too_long", "At most 2000 characters."));
        }

        if (input.StartDate is null)
        {
            errors.Add(new("startDate", "validation.required", "This field is required."));
        }

        if (input.EndDate is null)
        {
            errors.Add(new("endDate", "validation.required", "This field is required."));
        }
        else if (input.StartDate is { } s && input.EndDate is { } e)
        {
            if (e <= s)
            {
                errors.Add(new("endDate", "education.academic_years.dates_invalid", "The end date must be after the start date."));
            }
            else if (e > s.AddMonths(18))
            {
                errors.Add(new("endDate", "education.academic_years.too_long", "An academic year spans at most 18 months."));
            }
        }

        return errors.Count > 0 ? new ValidationError(errors) : null;
    }

    public static void Names(List<FieldError> errors, string? nameAr, string? nameEn, int max)
    {
        foreach ((string field, string? value) in new[] { ("nameAr", nameAr), ("nameEn", nameEn) })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new(field, "validation.required", "This field is required."));
            }
            else if (value.Trim().Length > max)
            {
                errors.Add(new(field, "validation.too_long", $"At most {max} characters."));
            }
        }
    }

    public static async Task<bool> NameTakenAsync(EducationDbContext db, Guid companyId, Guid? id, AcademicYearInput input, CancellationToken ct)
    {
        string ar = Like(input.NameAr!);
        string en = Like(input.NameEn!);
        return await db.AcademicYears.AnyAsync(y => y.CompanyId == companyId && y.Id != id
            && (EF.Functions.ILike(y.NameAr, ar) || EF.Functions.ILike(y.NameEn, en)), ct);
    }

    public static string Like(string value) => value.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}

internal static class TermWrites
{
    public static async Task<Result<TermItem>> SaveAsync(
        EducationDbContext db, Guid companyId, Guid yearId, Guid? branchId, AcademicTerm? term, TermInput input, uint? expected, CancellationToken ct)
    {
        if (await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId && y.CompanyId == companyId, ct) is not { } year)
        {
            return EducationErrors.YearNotFound;
        }

        if (year.Status == AcademicYearStatus.Archived)
        {
            return EducationErrors.YearArchived;
        }

        if (term is not null && expected is { } v && v != term.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        List<FieldError> errors = [];
        CalendarValidation.Names(errors, input.NameAr, input.NameEn, AcademicYear.NameMaxLength);
        TermKind kind = TermKind.Regular;
        if (input.Kind is { } k && !Enum.TryParse(k, true, out kind))
        {
            errors.Add(new("kind", "validation.invalid", "Regular or Supplementary."));
        }

        TermStatus status = term?.Status ?? TermStatus.Planned;
        if (input.Status is { } st && !Enum.TryParse(st, true, out status))
        {
            errors.Add(new("status", "validation.invalid", "Planned, Active or Completed."));
        }

        if (input.StartDate is not { } start || input.EndDate is not { } end)
        {
            errors.Add(new(input.StartDate is null ? "startDate" : "endDate", "validation.required", "This field is required."));
            return new ValidationError(errors);
        }

        if (end < start)
        {
            errors.Add(new("endDate", "validation.out_of_range", "The end date must not be before the start date."));
        }
        else if (start < year.StartDate || end > year.EndDate)
        {
            errors.Add(new("startDate", "education.terms.outside_year", "A term lies within its academic year."));
        }

        if (input.Sequence is < 1)
        {
            errors.Add(new("sequence", "validation.out_of_range", "At least 1."));
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        Guid? id = term?.Id;
        IQueryable<AcademicTerm> calendar = db.AcademicTerms.Where(t => t.AcademicYearId == yearId && t.BranchId == branchId && t.Id != id);
        int sequence = input.Sequence ?? term?.Sequence ?? (await calendar.MaxAsync(t => (int?)t.Sequence, ct) ?? 0) + 1;
        if (await calendar.AnyAsync(t => t.Sequence == sequence, ct))
        {
            return EducationErrors.TermSequenceTaken;
        }

        string ar = CalendarValidation.Like(input.NameAr!);
        string en = CalendarValidation.Like(input.NameEn!);
        if (await calendar.AnyAsync(t => EF.Functions.ILike(t.NameAr, ar) || EF.Functions.ILike(t.NameEn, en), ct))
        {
            return EducationErrors.TermNameTaken;
        }

        if (kind == TermKind.Regular
            && await calendar.Where(t => t.Kind == TermKind.Regular && t.StartDate <= end && t.EndDate >= start).FirstOrDefaultAsync(ct) is { } clash)
        {
            return EducationErrors.TermOverlap.WithExtension("termId", clash.Id).WithExtension("termName", clash.NameEn);
        }

        if (term is null)
        {
            term = AcademicTerm.Create(yearId, branchId);
            db.AcademicTerms.Add(term);
        }

        term.Set(kind, input.NameAr!, input.NameEn!, start, end, sequence, status);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            return EducationErrors.TermOverlap;
        }

        return CalendarMapping.Term(term);
    }

    public static async Task<Result> DeleteAsync(EducationDbContext db, Guid companyId, Guid termId, Guid? branchId, CancellationToken ct)
    {
        AcademicTerm? term = await db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == termId && t.BranchId == branchId, ct);
        if (term is null || !await db.AcademicYears.AnyAsync(y => y.Id == term.AcademicYearId && y.CompanyId == companyId, ct))
        {
            return EducationErrors.TermNotFound;
        }

        if (await db.GradeSubjectPeriods.AnyAsync(p => p.StartTermId == termId || p.EndTermId == termId, ct)
            || await db.TeachingAssignments.AnyAsync(a => a.StartTermId == termId || a.EndTermId == termId, ct))
        {
            return EducationErrors.TermInUse;
        }

        db.AcademicTerms.Remove(term);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Branch terms need the company setting (D5) and an open branch year.</summary>
    public static async Task<Error?> BranchTermsBlockedAsync(
        EducationDbContext db, ISettingsReader settings, Guid companyId, Guid branchId, Guid yearId, CancellationToken ct)
    {
        if (!await settings.GetEffectiveAsync<bool>(EducationSettings.BranchTermsAllowed, SettingScope.ForBranch(companyId, branchId), ct))
        {
            return EducationErrors.BranchTermsNotAllowed;
        }

        return await db.BranchYears.AnyAsync(b => b.BranchId == branchId && b.AcademicYearId == yearId && b.Status == BranchYearStatus.Closed, ct)
            ? EducationErrors.CalendarYearClosed
            : null;
    }
}

internal static class CalendarMapping
{
    public static TermItem Term(AcademicTerm t) => new(
        t.Id, t.AcademicYearId, t.BranchId, t.Kind.ToString(), t.NameAr, t.NameEn, t.StartDate, t.EndDate, t.Sequence, t.Status.ToString(), t.Version);

    public static async Task<AcademicYearDetails> DetailsAsync(EducationDbContext db, AcademicYear year, CancellationToken ct)
    {
        List<AcademicTerm> terms = await db.AcademicTerms.AsNoTracking().Where(t => t.AcademicYearId == year.Id)
            .OrderBy(t => t.BranchId).ThenBy(t => t.Sequence).ToListAsync(ct);
        List<BranchAcademicYear> branches = await db.BranchYears.AsNoTracking().Where(b => b.AcademicYearId == year.Id).ToListAsync(ct);
        return new AcademicYearDetails(year.Id, year.NameAr, year.NameEn, year.DescriptionAr, year.DescriptionEn, year.StartDate, year.EndDate,
            year.Status.ToString(), [.. terms.Select(Term)],
            [.. branches.Select(b => new BranchYearItem(b.BranchId, b.Status.ToString(), b.StartedAt, b.ClosedAt))], year.Version);
    }

    public static async Task<BranchCalendar> BranchCalendarAsync(
        EducationDbContext db, ISettingsReader settings, Guid companyId, Guid branchId, CancellationToken ct)
    {
        List<AcademicYear> years = await db.AcademicYears.AsNoTracking()
            .Where(y => y.CompanyId == companyId && y.Status != AcademicYearStatus.Archived).OrderByDescending(y => y.StartDate).ToListAsync(ct);
        Guid[] ids = [.. years.Select(y => y.Id)];
        List<BranchAcademicYear> rows = await db.BranchYears.AsNoTracking().Where(b => b.BranchId == branchId && ids.Contains(b.AcademicYearId)).ToListAsync(ct);
        List<AcademicTerm> terms = await db.AcademicTerms.AsNoTracking()
            .Where(t => ids.Contains(t.AcademicYearId) && (t.BranchId == null || t.BranchId == branchId)).OrderBy(t => t.Sequence).ToListAsync(ct);
        bool allowed = await settings.GetEffectiveAsync<bool>(EducationSettings.BranchTermsAllowed, SettingScope.ForBranch(companyId, branchId), ct);

        return new BranchCalendar(branchId, allowed,
        [
            .. years.Select(y =>
            {
                BranchAcademicYear? row = rows.FirstOrDefault(r => r.AcademicYearId == y.Id);
                bool own = allowed && terms.Any(t => t.AcademicYearId == y.Id && t.BranchId == branchId);
                return new BranchCalendarYear(y.Id, y.NameAr, y.NameEn, y.StartDate, y.EndDate, y.Status.ToString(),
                    (row?.Status ?? BranchYearStatus.Planned).ToString(), row?.StartedAt, row?.ClosedAt, own,
                    [.. terms.Where(t => t.AcademicYearId == y.Id && (own ? t.BranchId == branchId : t.BranchId == null)).Select(Term)]);
            }),
        ]);
    }
}
