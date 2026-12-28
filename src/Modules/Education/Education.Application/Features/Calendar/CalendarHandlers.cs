using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Education.Contracts;
using Education.Contracts.Calendar;
using Education.Domain;
using Education.Domain.Calendar;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Education.Application.Features.Calendar;

internal sealed class ListAcademicYearsHandler(EducationDbContext db)
    : IQueryHandler<ListAcademicYearsQuery, IReadOnlyList<AcademicYearItem>>
{
    public async Task<Result<IReadOnlyList<AcademicYearItem>>> HandleAsync(ListAcademicYearsQuery query, CancellationToken ct = default)
    {
        List<AcademicYear> years = await db.AcademicYears.AsNoTracking()
            .Where(y => query.IncludeArchived || y.Status != AcademicYearStatus.Archived)
            .OrderByDescending(y => y.StartDate)
            .ToListAsync(ct);
        return years.Select(y => new AcademicYearItem(y.Id, y.NameAr, y.NameEn, y.StartDate, y.EndDate, y.Status.ToString())).ToList();
    }
}

internal sealed class GetAcademicYearHandler(EducationDbContext db) : IQueryHandler<GetAcademicYearQuery, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(GetAcademicYearQuery query, CancellationToken ct = default) =>
        await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == query.Id, ct) is { } year
            ? await CalendarMapping.DetailsAsync(db, year, ct)
            : EducationErrors.YearNotFound;
}

internal sealed class CreateAcademicYearHandler(EducationDbContext db, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateAcademicYearCommand, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(CreateAcademicYearCommand command, CancellationToken ct = default)
    {
        if (CalendarValidation.Year(command.Input) is { } invalid)
        {
            return invalid;
        }

        if (await CalendarValidation.NameTakenAsync(db, null, command.Input, ct))
        {
            return EducationErrors.YearNameTaken;
        }

        var year = AcademicYear.Create(clock.GetUtcNow(), user.UserId);
        year.Set(command.Input.NameAr!, command.Input.NameEn!, command.Input.DescriptionAr, command.Input.DescriptionEn,
            command.Input.StartDate!.Value, command.Input.EndDate!.Value);
        db.AcademicYears.Add(year);
        await db.SaveChangesAsync(ct);
        return await CalendarMapping.DetailsAsync(db, year, ct);
    }
}

internal sealed class UpdateAcademicYearHandler(EducationDbContext db)
    : ICommandHandler<UpdateAcademicYearCommand, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(UpdateAcademicYearCommand command, CancellationToken ct = default)
    {
        await db.LockYearAsync(command.Id, ct);
        if (await db.AcademicYears.FirstOrDefaultAsync(y => y.Id == command.Id, ct) is not { } year)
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

        if (await CalendarValidation.NameTakenAsync(db, year.Id, command.Input, ct))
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

/// <summary>Planned → Active → Completed → Archived; Completed → Active reopens (FR-EDU-001 lifecycle). Activating
/// starts the year for every branch, completing closes it; at most one year is active (one calendar, A10).</summary>
internal sealed class ChangeAcademicYearStatusHandler(EducationDbContext db, TimeProvider clock)
    : ICommandHandler<ChangeAcademicYearStatusCommand, AcademicYearDetails>
{
    public async Task<Result<AcademicYearDetails>> HandleAsync(ChangeAcademicYearStatusCommand command, CancellationToken ct = default)
    {
        await db.LockYearAsync(command.Id, ct);
        if (await db.AcademicYears.FirstOrDefaultAsync(y => y.Id == command.Id, ct) is not { } year)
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

        if (status == AcademicYearStatus.Active
            && await db.AcademicYears.FirstOrDefaultAsync(y => y.Id != year.Id && y.Status == AcademicYearStatus.Active, ct) is { } active)
        {
            return EducationErrors.YearActiveExists.WithExtension("activeAcademicYearId", active.Id);
        }

        year.SetStatus(status);
        db.Outbox().Enqueue(new AcademicYearStatusChanged(Guid.CreateVersion7(), clock.GetUtcNow(), year.Id));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return EducationErrors.YearActiveExists;
        }

        return await CalendarMapping.DetailsAsync(db, year, ct);
    }
}

internal sealed class CreateTermHandler(EducationDbContext db) : ICommandHandler<CreateTermCommand, TermItem>
{
    public Task<Result<TermItem>> HandleAsync(CreateTermCommand command, CancellationToken ct = default) =>
        TermWrites.SaveAsync(db, [], command.AcademicYearId, null, command.Input, null, ct);
}

internal sealed class UpdateTermHandler(EducationDbContext db, IEnumerable<ITermUsage> usage) : ICommandHandler<UpdateTermCommand, TermItem>
{
    public async Task<Result<TermItem>> HandleAsync(UpdateTermCommand command, CancellationToken ct = default) =>
        // Only the year, which never changes, is read before the lock.
        await db.AcademicTerms.Where(t => t.Id == command.TermId).Select(t => (Guid?)t.AcademicYearId).FirstOrDefaultAsync(ct) is { } yearId
            ? await TermWrites.SaveAsync(db, usage, yearId, command.TermId, command.Input, command.ExpectedVersion, ct)
            : EducationErrors.TermNotFound;
}

internal sealed class DeleteTermHandler(EducationDbContext db, IEnumerable<ITermUsage> usage) : ICommandHandler<DeleteTermCommand>
{
    public Task<Result> HandleAsync(DeleteTermCommand command, CancellationToken ct = default) =>
        TermWrites.DeleteAsync(db, usage, command.TermId, ct);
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

    public static async Task<bool> NameTakenAsync(EducationDbContext db, Guid? id, AcademicYearInput input, CancellationToken ct)
    {
        string ar = Like(input.NameAr!);
        string en = Like(input.NameEn!);
        return await db.AcademicYears.AnyAsync(y => y.Id != id
            && (EF.Functions.ILike(y.NameAr, ar) || EF.Functions.ILike(y.NameEn, en)), ct);
    }

    public static string Like(string value) => value.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}

internal static class TermWrites
{
    /// <param name="usage">Asked only when a stored term gets another type or another place in the order.</param>
    /// <param name="termId">The term to change; null adds one.</param>
    public static async Task<Result<TermItem>> SaveAsync(
        EducationDbContext db, IEnumerable<ITermUsage> usage, Guid yearId, Guid? termId, TermInput input, uint? expected, CancellationToken ct)
    {
        await db.LockYearAsync(yearId, ct);
        AcademicTerm? term = null;
        if (termId is not null && (term = await db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == termId, ct)) is null)
        {
            return EducationErrors.TermNotFound;
        }

        if (await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId, ct) is not { } year)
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

        if (term is not null && kind != term.Kind && await InUseAsync(db, usage, term.Id, ct))
        {
            return EducationErrors.TermInUse;
        }

        IQueryable<AcademicTerm> calendar = db.AcademicTerms.Where(t => t.AcademicYearId == yearId && t.Id != termId);
        int sequence = input.Sequence ?? term?.Sequence ?? (await calendar.MaxAsync(t => (int?)t.Sequence, ct) ?? 0) + 1;
        if (await calendar.AnyAsync(t => t.Sequence == sequence, ct))
        {
            return EducationErrors.TermSequenceTaken;
        }

        // What uses a term compares it with others by the sequence, so past another one its end could come before its start.
        if (term is not null && sequence != term.Sequence
            && await calendar.AnyAsync(t => t.Sequence > term.Sequence != t.Sequence > sequence, ct) && await InUseAsync(db, usage, term.Id, ct))
        {
            return EducationErrors.TermInUse;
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
            term = AcademicTerm.Create(yearId);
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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return EducationErrors.TermSequenceTaken;
        }

        return CalendarMapping.Term(term);
    }

    public static async Task<Result> DeleteAsync(EducationDbContext db, IEnumerable<ITermUsage> usage, Guid termId, CancellationToken ct)
    {
        // Only the year, which never changes, is read before the lock.
        if (await db.AcademicTerms.Where(t => t.Id == termId).Select(t => (Guid?)t.AcademicYearId).FirstOrDefaultAsync(ct) is not { } yearId)
        {
            return EducationErrors.TermNotFound;
        }

        await db.LockYearAsync(yearId, ct);
        if (await db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == termId, ct) is not { } term)
        {
            return EducationErrors.TermNotFound;
        }

        if (await InUseAsync(db, usage, termId, ct))
        {
            return EducationErrors.TermInUse;
        }

        db.AcademicTerms.Remove(term);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Asked while the caller holds the lock of the year, so nothing starts to use the term meanwhile.</summary>
    private static async Task<bool> InUseAsync(EducationDbContext db, IEnumerable<ITermUsage> usage, Guid termId, CancellationToken ct)
    {
        if (await db.GradeSubjectPeriods.AnyAsync(p => p.StartTermId == termId || p.EndTermId == termId, ct)
            || await db.TeachingAssignments.AnyAsync(a => a.StartTermId == termId || a.EndTermId == termId, ct))
        {
            return true;
        }

        foreach (ITermUsage source in usage)
        {
            if (await source.IsUsedAsync(termId, ct))
            {
                return true;
            }
        }

        return false;
    }
}

internal static class CalendarMapping
{
    public static TermItem Term(AcademicTerm t) => new(
        t.Id, t.AcademicYearId, t.Kind.ToString(), t.NameAr, t.NameEn, t.StartDate, t.EndDate, t.Sequence, t.Status.ToString(), t.Version);

    public static async Task<AcademicYearDetails> DetailsAsync(EducationDbContext db, AcademicYear year, CancellationToken ct)
    {
        List<AcademicTerm> terms = await db.AcademicTerms.AsNoTracking().Where(t => t.AcademicYearId == year.Id)
            .OrderBy(t => t.Sequence).ToListAsync(ct);
        return new AcademicYearDetails(year.Id, year.NameAr, year.NameEn, year.DescriptionAr, year.DescriptionEn, year.StartDate, year.EndDate,
            year.Status.ToString(), [.. terms.Select(Term)], year.Version);
    }
}
