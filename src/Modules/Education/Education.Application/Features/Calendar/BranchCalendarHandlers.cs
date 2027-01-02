using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Education.Contracts;
using Education.Contracts.Calendar;
using Education.Domain;
using Education.Domain.Calendar;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Education.Application.Features.Calendar;

internal sealed class GetBranchCalendarSettingsHandler(EducationDbContext db)
    : IQueryHandler<GetBranchCalendarSettingsQuery, BranchCalendarSettingsDetails>
{
    public async Task<Result<BranchCalendarSettingsDetails>> HandleAsync(GetBranchCalendarSettingsQuery query, CancellationToken ct = default) =>
        BranchCalendarWrites.Details(
            await db.BranchCalendarSettings.AsNoTracking().FirstOrDefaultAsync(s => s.BranchId == query.BranchId, ct)
            ?? BranchCalendarSettings.Default(query.BranchId));
}

internal sealed class SetSchoolDaysHandler(EducationDbContext db) : ICommandHandler<SetSchoolDaysCommand, BranchCalendarSettingsDetails>
{
    private static readonly Dictionary<string, DayOfWeek> DaysByName =
        Enum.GetValues<DayOfWeek>().ToDictionary(d => d.ToString(), StringComparer.OrdinalIgnoreCase);

    public async Task<Result<BranchCalendarSettingsDetails>> HandleAsync(SetSchoolDaysCommand command, CancellationToken ct = default)
    {
        if (command.Days is not { Count: > 0 } days)
        {
            return new ValidationError([new("days", "validation.required", "Choose at least one school day.")]);
        }

        return days.All(d => d is not null && DaysByName.ContainsKey(d))
            ? await BranchCalendarWrites.SaveAsync(db, command.BranchId, command.ExpectedVersion, s => s.SetSchoolDays(days.Select(d => DaysByName[d])), ct)
            : new ValidationError([new("days", "validation.invalid", "sunday, monday, tuesday, wednesday, thursday, friday or saturday.")]);
    }
}

internal sealed class SetSchoolDayLengthHandler(EducationDbContext db)
    : ICommandHandler<SetSchoolDayLengthCommand, BranchCalendarSettingsDetails>
{
    public async Task<Result<BranchCalendarSettingsDetails>> HandleAsync(SetSchoolDayLengthCommand command, CancellationToken ct = default)
    {
        if (command.Minutes is not { } minutes)
        {
            return new ValidationError([new("minutes", "validation.required", "This field is required.")]);
        }

        return minutes is > 0 and <= BranchCalendarSettings.SchoolDayMaxMinutes
            ? await BranchCalendarWrites.SaveAsync(db, command.BranchId, command.ExpectedVersion, s => s.SetSchoolDayMinutes(minutes), ct)
            : new ValidationError([new("minutes", "validation.out_of_range", $"1 to {BranchCalendarSettings.SchoolDayMaxMinutes} minutes.")]);
    }
}

internal sealed class ListDaysOffHandler(EducationDbContext db) : IQueryHandler<ListDaysOffQuery, IReadOnlyList<DayOffItem>>
{
    public async Task<Result<IReadOnlyList<DayOffItem>>> HandleAsync(ListDaysOffQuery query, CancellationToken ct = default) =>
        await db.DaysOff.AsNoTracking()
            .Where(d => d.BranchId == query.BranchId
                && (query.From == null || d.EndDate >= query.From) && (query.To == null || d.StartDate <= query.To))
            .OrderBy(d => d.StartDate)
            .Select(d => new DayOffItem(d.Id, d.NameAr, d.NameEn, d.StartDate, d.EndDate, d.Version))
            .ToListAsync(ct);
}

internal sealed class AddDayOffHandler(EducationDbContext db, ICurrentUser user, TimeProvider clock) : ICommandHandler<AddDayOffCommand, DayOffItem>
{
    public async Task<Result<DayOffItem>> HandleAsync(AddDayOffCommand command, CancellationToken ct = default)
    {
        if (DayOffWrites.Invalid(command.NameAr, command.NameEn, command.StartDate, command.EndDate) is { } invalid)
        {
            return invalid;
        }

        DateOnly start = command.StartDate!.Value;
        DateOnly end = command.EndDate ?? start;
        await DayOffWrites.LockAsync(db, command.BranchId, ct);
        DateTimeOffset now = clock.GetUtcNow();
        var dayOff = DayOff.Create(command.BranchId, command.NameAr!, command.NameEn!, start, end, now, user.UserId);
        db.DaysOff.Add(dayOff);
        db.Outbox().Enqueue(new DayOffAdded(Guid.CreateVersion7(), now, command.BranchId, dayOff.Id, start, end, user.UserId));
        return await DayOffWrites.SaveAsync(db, dayOff, ct);
    }
}

internal sealed class UpdateDayOffHandler(EducationDbContext db, ICurrentUser user, TimeProvider clock) : ICommandHandler<UpdateDayOffCommand, DayOffItem>
{
    public async Task<Result<DayOffItem>> HandleAsync(UpdateDayOffCommand command, CancellationToken ct = default)
    {
        if (DayOffWrites.Invalid(command.NameAr, command.NameEn, command.StartDate, command.EndDate) is { } invalid)
        {
            return invalid;
        }

        await DayOffWrites.LockAsync(db, command.BranchId, ct);
        if (await db.DaysOff.FirstOrDefaultAsync(d => d.Id == command.Id && d.BranchId == command.BranchId, ct) is not { } dayOff)
        {
            return EducationErrors.DayOffNotFound;
        }

        if (command.ExpectedVersion is { } v && v != dayOff.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        dayOff.Rename(command.NameAr!, command.NameEn!);
        DateOnly start = command.StartDate!.Value;
        DateOnly end = command.EndDate ?? start;
        if ((start, end) != (dayOff.StartDate, dayOff.EndDate))
        {
            DateTimeOffset now = clock.GetUtcNow();
            db.Outbox().Enqueue(new DayOffDatesChanged(
                Guid.CreateVersion7(), now, command.BranchId, dayOff.Id, dayOff.StartDate, dayOff.EndDate, start, end, user.UserId));
            dayOff.Move(start, end, now);
        }

        return await DayOffWrites.SaveAsync(db, dayOff, ct);
    }
}

internal sealed class RemoveDayOffHandler(EducationDbContext db) : ICommandHandler<RemoveDayOffCommand>
{
    public async Task<Result> HandleAsync(RemoveDayOffCommand command, CancellationToken ct = default)
    {
        await DayOffWrites.LockAsync(db, command.BranchId, ct);
        if (await db.DaysOff.FirstOrDefaultAsync(d => d.Id == command.Id && d.BranchId == command.BranchId, ct) is not { } dayOff)
        {
            return EducationErrors.DayOffNotFound;
        }

        db.DaysOff.Remove(dayOff);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class DayOffWrites
{
    public static ValidationError? Invalid(string? nameAr, string? nameEn, DateOnly? start, DateOnly? end)
    {
        List<FieldError> errors = [];
        CalendarValidation.Names(errors, nameAr, nameEn, DayOff.NameMaxLength);
        if (start is null)
        {
            errors.Add(new("startDate", "validation.required", "This field is required."));
        }
        else if (end < start)
        {
            errors.Add(new("endDate", "validation.out_of_range", "The end date must not be before the start date."));
        }

        return errors.Count > 0 ? new ValidationError(errors) : null;
    }

    /// <summary>Two requests for one branch are checked one after the other: left to the constraint alone, they can deadlock.</summary>
    public static Task LockAsync(EducationDbContext db, Guid branchId, CancellationToken ct) => db.Database.LockAsync("education.days_off", branchId, ct);

    /// <summary>Saves it, unless another Day off of the branch has one of its dates. The branch is locked by now.</summary>
    public static async Task<Result<DayOffItem>> SaveAsync(EducationDbContext db, DayOff dayOff, CancellationToken ct)
    {
        if (await db.DaysOff.AnyAsync(
            d => d.BranchId == dayOff.BranchId && d.Id != dayOff.Id && d.StartDate <= dayOff.EndDate && d.EndDate >= dayOff.StartDate, ct))
        {
            return EducationErrors.DayOffOverlap;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            return EducationErrors.DayOffOverlap;
        }

        return new DayOffItem(dayOff.Id, dayOff.NameAr, dayOff.NameEn, dayOff.StartDate, dayOff.EndDate, dayOff.Version);
    }
}

internal static class BranchCalendarWrites
{
    /// <summary>Changes the branch's settings; the first change of a branch stores its row.</summary>
    public static async Task<Result<BranchCalendarSettingsDetails>> SaveAsync(
        EducationDbContext db, Guid branchId, uint? expected, Action<BranchCalendarSettings> change, CancellationToken ct)
    {
        BranchCalendarSettings? settings = await db.BranchCalendarSettings.FirstOrDefaultAsync(s => s.BranchId == branchId, ct);
        if (settings is null)
        {
            settings = BranchCalendarSettings.Default(branchId);
            db.BranchCalendarSettings.Add(settings);
        }

        if (expected is { } v && v != settings.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        change(settings);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first changes at once.
            return ConcurrencyErrors.Conflict;
        }

        return Details(settings);
    }

    public static BranchCalendarSettingsDetails Details(BranchCalendarSettings s) =>
        new(s.SchoolDays, s.SchoolDayMinutes, s.Version);
}
