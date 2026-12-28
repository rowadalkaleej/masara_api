using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Students;
using Students.Contracts.Erasure;
using Students.Domain;
using Students.Domain.Erasure;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>Who was kept long enough. Worked out on every read: nothing keeps who is due.</summary>
internal sealed class EndedPeriodReads(StudentsDbContext db, ErasurePeriodReads periods, TimeProvider clock)
{
    public async Task<EndedPeriods> ListAsync(CancellationToken ct)
    {
        KeepingPeriods years = await periods.PeriodsAsync(ct);
        // A day more than the shortest period can need, because no clock is a whole day ahead of UTC. The days themselves are compared below.
        DateTimeOffset tomorrow = clock.GetUtcNow().AddDays(1);
        DateTimeOffset leftBefore = tomorrow.AddYears(-years.Years);
        DateTimeOffset madeBefore = tomorrow.AddYears(-years.ApplicantYears);
        List<Student> students = await db.Students.AsNoTracking()
            .Where(s => s.Status == StudentStatus.Applicant ? s.CreatedAt <= madeBefore : s.Status != StudentStatus.Active && (s.LeftAt == null || s.LeftAt <= leftBefore))
            .OrderBy(s => s.FullNameAr).ThenBy(s => s.Id).ToListAsync(ct);
        Guid[] ids = [.. students.Select(s => s.Id)];
        IReadOnlyDictionary<Guid, StudentKeeping> keeping = await periods.OfManyAsync(students, years, ct);
        HashSet<Guid> held = [.. await db.ErasureHolds.Where(h => h.LiftedAt == null && ids.Contains(h.StudentId)).Select(h => h.StudentId).ToListAsync(ct)];
        HashSet<Guid> asked = [.. await db.ErasureRequests.Where(r => r.Decision == null && ids.Contains(r.StudentId)).Select(r => r.StudentId).ToListAsync(ct)];

        EndedPeriodItem[] ended = [.. students.Select(s => ItemOf(s, keeping[s.Id], asked.Contains(s.Id))).OfType<EndedPeriodItem>()];
        return new EndedPeriods(
            [.. ended.Where(e => !held.Contains(e.StudentId))],
            [.. ended.Where(e => held.Contains(e.StudentId))],
            [.. students.Where(s => keeping[s.Id].Until == KeptUntil.Unknown)
                .Select(s => new StudentWithoutDay(s.Id, s.FullNameAr, s.FullNameEn, s.StudentNumber, s.BranchId, s.Status.ToString()))]);
    }

    /// <summary>What goes now, or null when no period has ended.</summary>
    public static ErasureParts? PartsOf(StudentKeeping keeping) => (keeping.RestIsDue, keeping.MedicalIsDue) switch
    {
        (true, true) => ErasureParts.All,
        (true, false) => ErasureParts.Rest,
        (false, true) => ErasureParts.Medical,
        _ => null,
    };

    private static EndedPeriodItem? ItemOf(Student s, StudentKeeping keeping, bool hasOpenRequest) => PartsOf(keeping) is not { } parts ? null
        : new EndedPeriodItem(s.Id, s.FullNameAr, s.FullNameEn, s.StudentNumber, s.BranchId, s.Status.ToString(), keeping.LeftOn,
            s.Status == StudentStatus.Applicant ? nameof(StudentStatus.Applicant) : keeping.MedicalIsDue ? nameof(ErasureParts.Medical) : nameof(ErasureParts.Rest),
            (keeping.MedicalIsDue ? keeping.Until.Medical : keeping.Until.Rest)!.Value, ErasureWrites.NamesOf(parts), hasOpenRequest);
}

internal sealed class ListEndedPeriodsHandler(EndedPeriodReads reads) : IQueryHandler<ListEndedPeriodsQuery, EndedPeriods>
{
    public async Task<Result<EndedPeriods>> HandleAsync(ListEndedPeriodsQuery query, CancellationToken ct = default) => await reads.ListAsync(ct);
}

internal sealed class EraseEndedPeriodValidator : AbstractValidator<EraseEndedPeriodCommand>
{
    public EraseEndedPeriodValidator()
    {
        RuleFor(c => c.Parts).NotEmpty();
        RuleForEach(c => c.Parts).Must(p => EraseEndedPeriodHandler.TryRead(p, out _)).WithErrorCode("validation.invalid");
    }
}

internal sealed class EraseEndedPeriodHandler(StudentsDbContext db, ErasureWrites writes, ErasurePeriodReads periods)
    : ICommandHandler<EraseEndedPeriodCommand, ErasedStudent>
{
    public async Task<Result<ErasedStudent>> HandleAsync(EraseEndedPeriodCommand command, CancellationToken ct = default)
    {
        await writes.LockStudentAsync(command.StudentId, ct);
        if (await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.StudentId, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (student.Status == StudentStatus.Active)
        {
            return StudentsErrors.ErasureStudentActive;
        }

        StudentKeeping keeping = await periods.OfAsync(student, ct);
        if (EndedPeriodReads.PartsOf(keeping) is not { } parts)
        {
            return StudentsErrors.ErasurePeriodNotEnded;
        }

        ErasureParts asked = command.Parts!.Aggregate(default(ErasureParts), (all, p) => TryRead(p, out ErasureParts part) ? all | part : all);
        if (asked != parts)
        {
            return StudentsErrors.ErasurePartsChanged;
        }

        // The erasure would take the contact of who asked, and they would never get an answer.
        return await db.ErasureRequests.AnyAsync(r => r.StudentId == student.Id && r.Decision == null, ct)
            ? StudentsErrors.ErasureRequestOpen
            : await writes.EraseAsync(student, keeping, parts, ErasureReason.PeriodEnded, ct);
    }

    public static bool TryRead(string? name, out ErasureParts part) =>
        StudentMapping.TryParse(name, out part) && part is ErasureParts.Rest or ErasureParts.Medical;
}

/// <summary>Once a year, from 1 January at the school, raises <see cref="ErasurePeriodsEnded"/> when somebody is on the list. A run that missed the day makes up for
/// it. The year is saved with the event, also when nobody was on the list, so a second run finds it, and of two at once the database refuses one.</summary>
internal sealed class EndedPeriodsJob(StudentsDbContext db, EndedPeriodReads reads, SchoolDayReads days, TimeProvider clock) : IPeriodicJob
{
    public string Name => "students.ended-periods";

    public async Task RunAsync(CancellationToken ct)
    {
        int year = (await days.TodayAsync(null, ct)).Year;
        if (await db.ErasureYearNotices.AnyAsync(n => n.Year == year, ct))
        {
            return;
        }

        int students = (await reads.ListAsync(ct)).Ended.Count;
        DateTimeOffset now = clock.GetUtcNow();
        db.ErasureYearNotices.Add(new ErasureYearNotice { Year = year, LookedAt = now });
        if (students > 0)
        {
            db.Outbox().Enqueue(new ErasurePeriodsEnded(Guid.CreateVersion7(), now, students));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (StudentReads.IsUniqueViolation(ex))
        {
            // Another run was first, and told.
        }
    }
}
