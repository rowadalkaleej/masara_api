using System.Text.Json;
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
/// <param name="Today">In the student's branch.</param>
internal sealed record StudentKeeping(KeptUntil Until, bool RestGone, DateOnly? LeftOn, DateOnly Today)
{
    public bool RestIsDue => !RestGone && Until.RestEndedBy(Today);

    public bool MedicalIsDue => Until.MedicalEndedBy(Today);
}

internal sealed class ErasurePeriodReads(StudentsDbContext db, ISettingsReader settings, SchoolDayReads days)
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
        IReadOnlyDictionary<Guid, DateTimeOffset> changed = await LastChangesAsync([.. students.Where(s => s.Status == StudentStatus.Applicant)], ct);
        Dictionary<Guid, StudentKeeping> keeping = [];
        foreach (IGrouping<Guid, Student> inBranch in students.GroupBy(s => s.BranchId))
        {
            TimeZoneInfo zone = await days.ZoneAsync(inBranch.Key, ct);
            DateOnly today = await days.TodayAsync(inBranch.Key, ct);
            foreach (Student student in inBranch)
            {
                DateOnly? leftOn = student.LeftAt is { } left ? SchoolDayReads.DateIn(zone, left) : null;
                DateOnly? changedOn = changed.TryGetValue(student.Id, out DateTimeOffset at) ? SchoolDayReads.DateIn(zone, at) : null;
                keeping.Add(student.Id, new StudentKeeping(KeptUntil.Of(student.Status, leftOn, changedOn, periods), restGone.Contains(student.Id), leftOn, today));
            }
        }

        return keeping;
    }

    /// <summary>Those whose rest is gone. A student who came back after the erasure has a new file, which goes first.</summary>
    public async Task<IReadOnlySet<Guid>> WithoutRestAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct) =>
        (await db.Erasures.Where(e => studentIds.Contains(e.StudentId) && e.Rest
                && !db.Guardians.Any(g => g.StudentId == e.StudentId) && !db.Enrolments.Any(n => n.StudentId == e.StudentId))
            .Select(e => e.StudentId).Distinct().ToListAsync(ct)).ToHashSet();

    /// <summary>When the file of each of these applicants was changed last, by the audit log: by an entry about the student, or about anything of any module that
    /// names the student. Left out is who was enrolled once, and whose rest was erased without this being kept: nobody knows it any more.</summary>
    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> LastChangesAsync(IReadOnlyCollection<Student> applicants, CancellationToken ct)
    {
        Guid[] ids = [.. applicants.Select(s => s.Id)];
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, DateTimeOffset>();
        }

        List<Guid> enrolled = await db.Enrolments.Where(e => ids.Contains(e.StudentId)).Select(e => e.StudentId).Distinct().ToListAsync(ct);
        List<Guid> erased = await db.Erasures.Where(e => ids.Contains(e.StudentId) && e.Rest).Select(e => e.StudentId).Distinct().ToListAsync(ct);
        Student[] known = [.. applicants.Where(s => !enrolled.Contains(s.Id) && (s.FileChangedAt is not null || !erased.Contains(s.Id)))];
        string[] asText = [.. known.Select(s => s.Id.ToString())];
        var logged = (await db.Database.SqlQuery<LoggedChange>($"""
            WITH mentions AS (
                SELECT DISTINCT v.link ->> 'StudentId' AS student, a.entity_name, a.entity_id
                FROM shared.audit_logs a CROSS JOIN LATERAL (VALUES (a.old_values), (a.new_values)) v(link)
                WHERE v.link ->> 'StudentId' = ANY({asText}) AND a.entity_id IS NOT NULL
                UNION
                SELECT s.id, 'Student', s.id FROM unnest({asText}) s(id))
            SELECT m.student::uuid AS "StudentId", max(a.timestamp) AS "At"
            FROM mentions m JOIN shared.audit_logs a ON a.entity_name = m.entity_name AND a.entity_id = m.entity_id
            GROUP BY m.student
            """).ToListAsync(ct)).ToDictionary(c => c.StudentId, c => c.At);
        return known.ToDictionary(s => s.Id, s => new[] { s.CreatedAt, s.FileChangedAt ?? s.CreatedAt, logged.GetValueOrDefault(s.Id, s.CreatedAt) }.Max());
    }

    private sealed record LoggedChange(Guid StudentId, DateTimeOffset At);
}
