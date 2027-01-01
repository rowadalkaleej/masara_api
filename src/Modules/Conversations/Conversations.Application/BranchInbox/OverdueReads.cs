using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Infrastructure.Persistence;
using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Which conversations have waited for a Supervisor longer than the response time. Worked out each time it is
/// asked, so that a change of the response time or of a branch's calendar counts at once.</summary>
internal sealed class OverdueReads(
    ConversationsDbContext db, IStudentDirectory students, ResponseTimeReads responseTime, IBranchCalendar calendar, BranchClockReads branchClock,
    TimeProvider clock) : IOverdueConversations
{
    public async Task<IReadOnlyList<OverdueConversation>> GetAsync(Guid branchId, CancellationToken ct = default)
    {
        Guid[] inBranch = [.. await students.GetIdsInBranchAsync(branchId, ct)];
        var waiting = await db.Conversations.AsNoTracking().Where(c => c.HiddenAt == null && inBranch.Contains(c.StudentId))
            .Join(db.InboxEntries.Where(e => e.Status == ConversationStatus.WaitingForSupervisor), c => c.Id, e => e.ConversationId,
                (c, e) => new { c.Id, c.StudentId, c.Title, e.WaitingSince })
            .OrderBy(c => c.WaitingSince).ThenBy(c => c.Id).ToListAsync(ct);
        IReadOnlySet<Guid> overdue = await AmongAsync(branchId, waiting.ToDictionary(c => c.Id, c => c.WaitingSince), ct);
        waiting.RemoveAll(c => !overdue.Contains(c.Id));
        var about = (await students.GetAsync(waiting.Select(c => c.StudentId), ct))
            .ToDictionary(s => s.Id, s => new ConversationStudent(s.Id, s.FullNameAr, s.FullNameEn));
        return [.. waiting.Select(c => new OverdueConversation(c.Id, about[c.StudentId], c.Title, c.WaitingSince))];
    }

    /// <summary>Which of these conversations in the inbox of the branch are overdue now. They wait for a Supervisor, each
    /// since the moment given with it.</summary>
    public async Task<IReadOnlySet<Guid>> AmongAsync(Guid branchId, IReadOnlyDictionary<Guid, DateTimeOffset> waiting, CancellationToken ct)
    {
        if (waiting.Count == 0 || await responseTime.WorkingDaysAsync(ct) is not { } allowed)
        {
            return new HashSet<Guid>();
        }

        waiting = await CountedAsync(waiting, ct);
        if (waiting.Count == 0)
        {
            return new HashSet<Guid>();
        }

        TimeZoneInfo zone = await branchClock.ZoneAsync(branchId, ct);
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly[] workingDates = await WorkingDatesAsync(branchId, waiting.Values.Min(), now, zone, ct);
        return waiting.Where(w => WorkingDays.Between(w.Value, now, zone, workingDates) >= allowed).Select(w => w.Key).ToHashSet();
    }

    /// <summary>Since when each of them counts as waiting. While the student is suspended no Supervisor can answer: those are left out, and count from the
    /// end of the suspension afterwards.</summary>
    private async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> CountedAsync(IReadOnlyDictionary<Guid, DateTimeOffset> waiting, CancellationToken ct)
    {
        Guid[] ids = [.. waiting.Keys];
        Dictionary<Guid, Guid> about = await db.Conversations.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.StudentId, ct);
        var able = (await students.GetAsync(about.Values, ct)).Where(s => !s.IsSuspended).ToDictionary(s => s.Id, s => s.SuspensionEndedAt);
        return waiting.Where(w => able.ContainsKey(about[w.Key]))
            .ToDictionary(w => w.Key, w => able[about[w.Key]] is { } ended && ended > w.Value ? ended : w.Value);
    }

    /// <summary>Whether the Supervisors of the branch may be reminded now (see <see cref="ReminderHours"/>). It says nothing of
    /// what is overdue: that is marked at any hour.</summary>
    public async Task<bool> MayRemindNowAsync(Guid branchId, CancellationToken ct)
    {
        TimeZoneInfo zone = await branchClock.ZoneAsync(branchId, ct);
        DateTimeOffset now = clock.GetUtcNow();
        return ReminderHours.Include(now, zone, await WorkingDatesAsync(branchId, now, now, zone, ct));
    }

    /// <summary>The school days of the branch that are not a Day off, from the date of one moment to the date of the
    /// other.</summary>
    private async Task<DateOnly[]> WorkingDatesAsync(Guid branchId, DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone, CancellationToken ct)
    {
        return
        [
            .. (await calendar.GetDaysAsync(branchId, DateOf(from), DateOf(to), ct))
                .Where(d => d.IsSchoolDay && d.DayOffNameAr is null).Select(d => d.Date),
        ];

        DateOnly DateOf(DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
    }
}
