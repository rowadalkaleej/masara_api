using BuildingBlocks.Pagination;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Referrals;
using Diagnosis.Domain.Referrals;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Diagnosis.Application.Features.Referrals;

/// <summary>Referrals as the API shows them.</summary>
internal sealed class ReferralReads(DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory directory, PeopleReads people)
{
    public async Task<ReferralItem> ItemAsync(Referral referral, CancellationToken ct) => (await ItemsAsync([referral], ct))[0];

    public async Task<PageResponse<ReferralItem>> PageAsync(IQueryable<Referral> rows, int page, int pageSize, CancellationToken ct)
    {
        (int p, int size) = PageResponse<ReferralItem>.Normalize(page, pageSize);
        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(p, size, out int skip))
        {
            return PageResponse<ReferralItem>.Empty(p, size, total);
        }

        List<Referral> items = await rows.OrderByDescending(r => r.SentAt).ThenByDescending(r => r.Id).Skip(skip).Take(size).ToListAsync(ct);
        return new PageResponse<ReferralItem>(await ItemsAsync(items, ct), p, size, total);
    }

    /// <summary>The state was checked by the query's validator.</summary>
    public static IQueryable<Referral> Filter(IQueryable<Referral> rows, string? state, Guid? studentId)
    {
        if (state is not null)
        {
            ReferralState wanted = Enum.Parse<ReferralState>(state, ignoreCase: true);
            rows = rows.Where(r => r.State == wanted);
        }

        return studentId is { } student ? rows.Where(r => r.StudentId == student) : rows;
    }

    private async Task<IReadOnlyList<ReferralItem>> ItemsAsync(IReadOnlyList<Referral> referrals, CancellationToken ct)
    {
        Guid[] ids = [.. referrals.Select(r => r.Id)];
        var students = (await directory.GetAsync(referrals.Select(r => r.StudentId), ct)).ToDictionary(s => s.Id);
        ReadableStudents mine = await access.ReadableAsync(students.Values, ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(referrals.SelectMany(r => new[] { r.SentBy, r.DecidedBy }), ct);
        Dictionary<Guid, Guid> started = await db.EducationalDiagnoses.AsNoTracking().Where(d => d.ReferralId != null && ids.Contains(d.ReferralId.Value))
            .ToDictionaryAsync(d => d.ReferralId!.Value, d => d.Id, ct);
        Guid[] waiting = [.. referrals.Where(r => r.State == ReferralState.Submitted && mine.Readable.Contains(r.StudentId)).Select(r => r.StudentId)];
        List<Guid> approved = await db.LatestApprovedDiagnoses.Where(d => waiting.Contains(d.StudentId)).Select(d => d.StudentId).ToListAsync(ct);
        return [.. referrals.Select(r => new ReferralItem(
            r.Id, PeopleReads.NameOf(students[r.StudentId]), r.Report, r.State.ToString(), actors[r.SentBy], r.SentAt,
            r.DecidedBy is { } by ? actors[by] : null, r.DecidedAt, r.DeclineReason,
            mine.Readable.Contains(r.StudentId) && started.TryGetValue(r.Id, out Guid diagnosis) ? diagnosis : null,
            mine.Supervised.Contains(r.StudentId) && r.State == ReferralState.Submitted,
            r.State == ReferralState.Submitted && approved.Contains(r.StudentId)))];
    }
}
