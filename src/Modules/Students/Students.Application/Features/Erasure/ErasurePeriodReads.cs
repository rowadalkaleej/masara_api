using System.Text.Json;
using BuildingBlocks.Erasure;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;
using Students.Domain.Erasure;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>The date it is at the school: in the time zone set for the branch, or for the whole organization.</summary>
internal sealed class SchoolDayReads(ISettingsReader settings, TimeProvider clock)
{
    private static readonly string DefaultTimeZone =
        new ConfigurationSettings().GetDefinitions().Single(d => d.Key == ConfigurationSettings.TimeZone).DefaultValue.GetString()!;

    public async Task<DateOnly> TodayAsync(Guid? branchId, CancellationToken ct) => DateIn(await ZoneAsync(branchId, ct), clock.GetUtcNow());

    /// <summary>A stored time zone that this host does not know gives the default of the setting.</summary>
    public async Task<TimeZoneInfo> ZoneAsync(Guid? branchId, CancellationToken ct) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(
            await settings.GetEffectiveAsync<string>(
                ConfigurationSettings.TimeZone, branchId is { } branch ? SettingScope.ForBranch(branch) : SettingScope.Global, ct), out TimeZoneInfo? known)
            ? known
            : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);

    public static DateOnly DateIn(TimeZoneInfo zone, DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
}

/// <summary>Until when a student's data is kept, and what is left of it.</summary>
/// <param name="RestGone">The rest was erased, and nothing of it came back.</param>
/// <param name="LastLeftOn">Also of one who came back or applied again. No period counts from it.</param>
/// <param name="Today">In the student's branch.</param>
internal sealed record StudentKeeping(KeptUntil Until, bool RestGone, DateOnly? LeftOn, DateOnly? LastLeftOn, DateOnly Today)
{
    public bool RestIsDue => !RestGone && Until.RestEndedBy(Today);

    public bool MedicalIsDue => Until.MedicalEndedBy(Today);
}

internal sealed class ErasurePeriodReads(StudentsDbContext db, ISettingsReader settings, SchoolDayReads days, IEnumerable<IStudentLastChange> modules)
{
    public async Task<KeepingPeriods> PeriodsAsync(CancellationToken ct)
    {
        IReadOnlyDictionary<string, JsonElement> years = await settings.GetManyEffectiveAsync(
            [StudentsSettings.KeepYears, StudentsSettings.KeepMedicalYears, StudentsSettings.KeepApplicantYears], SettingScope.Global, ct);
        return new KeepingPeriods(
            years[StudentsSettings.KeepYears].GetInt32(), years[StudentsSettings.KeepMedicalYears].GetInt32(), years[StudentsSettings.KeepApplicantYears].GetInt32());
    }

    public async Task<StudentKeeping> OfAsync(Student student, CancellationToken ct) => (await OfManyAsync([student], await PeriodsAsync(ct), ct))[student.Id];

    public async Task<IReadOnlyDictionary<Guid, StudentKeeping>> OfManyAsync(IReadOnlyCollection<Student> students, KeepingPeriods periods, CancellationToken ct)
    {
        IReadOnlySet<Guid> restGone = await WithoutRestAsync([.. students.Select(s => s.Id)], ct);
        IReadOnlyDictionary<Guid, DateTimeOffset> changed = await LastChangesAsync([.. students.Where(s => s.Status == StudentStatus.Applicant && !s.HasAttended)], ct);
        Dictionary<Guid, StudentKeeping> keeping = [];
        foreach (IGrouping<Guid, Student> inBranch in students.GroupBy(s => s.BranchId))
        {
            TimeZoneInfo zone = await days.ZoneAsync(inBranch.Key, ct);
            DateOnly today = await days.TodayAsync(inBranch.Key, ct);
            foreach (Student student in inBranch)
            {
                DateOnly? leftOn = student.LeftAt is { } left ? SchoolDayReads.DateIn(zone, left) : null;
                DateOnly? lastLeftOn = student.LastLeftAt is { } last ? SchoolDayReads.DateIn(zone, last) : null;
                DateOnly? changedOn = changed.TryGetValue(student.Id, out DateTimeOffset at) ? SchoolDayReads.DateIn(zone, at) : null;
                keeping.Add(student.Id, new StudentKeeping(KeptUntil.Of(student.Status, student.HasAttended, leftOn, changedOn, periods), restGone.Contains(student.Id), leftOn, lastLeftOn, today));
            }
        }

        return keeping;
    }

    /// <summary>Those whose rest is gone. A student who came back after the erasure has a new file, which goes first.</summary>
    public async Task<IReadOnlySet<Guid>> WithoutRestAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct) =>
        (await db.Erasures.Where(e => studentIds.Contains(e.StudentId) && e.Rest
                && !db.Guardians.Any(g => g.StudentId == e.StudentId) && !db.Enrolments.Any(n => n.StudentId == e.StudentId))
            .Select(e => e.StudentId).Distinct().ToListAsync(ct)).ToHashSet();

    /// <summary>When the file of each of these applicants was changed last, as all modules know it. Left out is of whom that is not sure.</summary>
    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> LastChangesAsync(IReadOnlyCollection<Student> applicants, CancellationToken ct)
    {
        Guid[] ids = [.. applicants.Select(s => s.Id)];
        List<LastChange> all = [];
        foreach (IStudentLastChange module in ids.Length == 0 ? [] : modules)
        {
            all.AddRange(await module.GetAsync(ids, ct));
        }

        return all.GroupBy(c => c.StudentId).Where(c => c.All(x => x.IsSure)).ToDictionary(c => c.Key, c => c.Max(x => x.At)!.Value);
    }
}
