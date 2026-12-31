using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Students.Domain.Enrolments;
using Students.Domain.Scores;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Enrolments;

/// <summary>What a new enrolment gets from the others of the student in that year.</summary>
internal sealed class EnrolmentWrites(StudentsDbContext db, EnrolmentReads reads)
{
    /// <summary>For every new enrolment, whether the student is transferred, moved from a later term or enrolled again: puts on it the marks and levels that the student has for its
    /// terms, from whichever of the others they hang on, also one that ended before those terms. They keep their state. The year result stays.</summary>
    /// <param name="enrolment">Added, and not saved yet.</param>
    /// <param name="others">The others of the student in that year, as <see cref="EnrolmentReads.OfYearAsync"/> gives them before any of them is changed.</param>
    /// <param name="terms">Of the year.</param>
    public async Task TakeAlongAsync(Enrolment enrolment, IReadOnlyList<Enrolment> others, IReadOnlyList<TermSummary> terms, CancellationToken ct)
    {
        int first = terms.Single(t => t.Id == enrolment.StartTermId).Sequence;
        Guid[] termIds = [.. terms.Where(t => t.Sequence >= first).Select(t => t.Id)];
        Guid[] ids = [.. others.Select(e => e.Id)];
        await reads.LockForTakingAlongAsync(ids, ct);
        GoAlong(await db.Scores.Where(s => ids.Contains(s.EnrolmentId) && termIds.Contains(s.TermId)).ToListAsync(ct), PlaceOf, ids, enrolment);
        GoAlong(await db.TermLevels.Where(l => ids.Contains(l.EnrolmentId) && termIds.Contains(l.TermId)).ToListAsync(ct), PlaceOf, ids, enrolment);
    }

    /// <summary>For a transfer, after <see cref="TakeAlongAsync"/>: the new enrolment takes the place of these. Whatever still hangs on them goes along, also a mark of an earlier term
    /// and the year result, and they are removed. Saves before that: the database deletes what hangs on an enrolment when that goes, so everything has moved, in the database too,
    /// before it does.</summary>
    /// <param name="replaced">In the order of <see cref="EnrolmentReads.OfYearAsync"/>.</param>
    public async Task SaveAndReplaceAsync(Enrolment enrolment, IReadOnlyList<Enrolment> replaced, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        Guid[] ids = [.. replaced.Select(e => e.Id)];
        GoAlong(await db.Scores.Where(s => ids.Contains(s.EnrolmentId)).ToListAsync(ct), PlaceOf, ids, enrolment);
        GoAlong(await db.TermLevels.Where(l => ids.Contains(l.EnrolmentId)).ToListAsync(ct), PlaceOf, ids, enrolment);
        foreach (YearResult result in await db.YearResults.Where(r => ids.Contains(r.EnrolmentId)).ToListAsync(ct))
        {
            result.GoAlongTo(enrolment.Id);
        }

        await db.SaveChangesAsync(ct);
        db.Enrolments.RemoveRange(replaced);
    }

    private static (Guid, Guid) PlaceOf(SubjectScore score) => (score.GradeSubjectId, score.ComponentId);

    private static (Guid, Guid, int) PlaceOf(SubjectTermLevel level) => (level.GradeSubjectId, level.TermId, level.Period);

    /// <summary>Two entries can have the same place on the new enrolment, for example when a mark was entered again in the group after a move. One that was cleared and holds nothing
    /// never counts before one that does. Of the others that of the first enrolment counts.</summary>
    private void GoAlong<TEntry, TPlace>(List<TEntry> entries, Func<TEntry, TPlace> place, Guid[] enrolmentIds, Enrolment to)
        where TEntry : ScoreEntryBase
    {
        foreach (IGrouping<TPlace, TEntry> same in entries.OrderByDescending(e => e.HasValue).ThenBy(e => Array.IndexOf(enrolmentIds, e.EnrolmentId)).GroupBy(place))
        {
            same.First().GoAlongTo(to.Id);
            db.RemoveRange(same.Skip(1));
        }
    }
}
