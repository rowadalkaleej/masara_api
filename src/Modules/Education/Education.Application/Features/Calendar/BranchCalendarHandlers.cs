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
            .Select(d => new DayOffItem(d.Id, d.Name, d.StartDate, d.EndDate))
            .ToListAsync(ct);
}

internal sealed class AddDayOffHandler(EducationDbContext db, ICurrentUser user, TimeProvider clock) : ICommandHandler<AddDayOffCommand, DayOffItem>
{
    public async Task<Result<DayOffItem>> HandleAsync(AddDayOffCommand command, CancellationToken ct = default)
    {
        List<FieldError> errors = [];
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            errors.Add(new("name", "validation.required", "This field is required."));
        }
        else if (command.Name.Trim().Length > DayOff.NameMaxLength)
        {
            errors.Add(new("name", "validation.too_long", $"At most {DayOff.NameMaxLength} characters."));
        }

        if (command.StartDate is null)
        {
            errors.Add(new("startDate", "validation.required", "This field is required."));
        }
        else if (command.EndDate < command.StartDate)
        {
            errors.Add(new("endDate", "validation.out_of_range", "The end date must not be before the start date."));
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        DateOnly start = command.StartDate!.Value;
        DateOnly end = command.EndDate ?? start;

        // Two requests for one branch are checked one after the other: left to the constraint alone, they can deadlock.
        await db.Database.LockAsync("education.days_off", command.BranchId, ct);
        if (await db.DaysOff.AnyAsync(d => d.BranchId == command.BranchId && d.StartDate <= end && d.EndDate >= start, ct))
        {
            return EducationErrors.DayOffOverlap;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var dayOff = DayOff.Create(command.BranchId, command.Name!, start, end, now, user.UserId);
        db.DaysOff.Add(dayOff);
        db.Outbox().Enqueue(new DayOffAdded(Guid.CreateVersion7(), now, command.BranchId, dayOff.Id, start, end, user.UserId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            return EducationErrors.DayOffOverlap;
        }

        return new DayOffItem(dayOff.Id, dayOff.Name, dayOff.StartDate, dayOff.EndDate);
    }
}

internal sealed class RemoveDayOffHandler(EducationDbContext db) : ICommandHandler<RemoveDayOffCommand>
{
    public async Task<Result> HandleAsync(RemoveDayOffCommand command, CancellationToken ct = default)
    {
        if (await db.DaysOff.FirstOrDefaultAsync(d => d.Id == command.Id && d.BranchId == command.BranchId, ct) is not { } dayOff)
        {
            return EducationErrors.DayOffNotFound;
        }

        db.DaysOff.Remove(dayOff);
        await db.SaveChangesAsync(ct);
        return Result.Success();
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
