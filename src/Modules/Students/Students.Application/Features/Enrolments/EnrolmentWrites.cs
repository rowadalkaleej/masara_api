using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Students.Domain.Enrolments;
using Students.Domain.Scores;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Enrolments;

/// <summary>What every new enrolment does, whether the student is transferred, moved from a later term or enrolled again.</summary>
internal sealed class EnrolmentWrites(StudentsDbContext db, EnrolmentReads reads)
{
    /// <summary>Puts on the new enrolment the marks and levels that the student has for its terms, from whichever of the others they hang on: also one that ended before those
    /// terms. They keep their state. The year result stays, unless its enrolment is replaced. Saves only when some are replaced: the database deletes whatever still hangs on an
    /// enrolment when that goes, so everything has moved, in the database too, before it does.</summary>
    /// <param name="enrolment">Added, and not saved yet.</param>
    /// <param name="others">The others of the student in that year, as <see cref="EnrolmentReads.OfYearAsync"/> gives them before any of them is changed.</param>
    /// <param name="replaced">Those of the others that the new one takes the place of. All that is saved on them goes along, and they are removed.</param>
    /// <param name="terms">Of the year.</param>
    public async Task TakeAlongAsync(
        Enrolment enrolment, IReadOnlyList<Enrolment> others, IReadOnlyList<Enrolment> replaced, IReadOnlyList<TermSummary> terms, CancellationToken ct)
    {
        int first = terms.Single(t => t.Id == enrolment.StartTermId).Sequence;
        Guid[] termIds = [.. terms.Where(t => t.Sequence >= first).Select(t => t.Id)];
        Guid[] ids = [.. others.Select(e => e.Id)];
        Guid[] gone = [.. replaced.Select(e => e.Id)];
        await reads.LockForTakingAlongAsync(ids, ct);
        GoAlong(await db.Scores.Where(s => gone.Contains(s.EnrolmentId) || ids.Contains(s.EnrolmentId) && termIds.Contains(s.TermId)).ToListAsync(ct),
            s => (s.GradeSubjectId, s.ComponentId));
        GoAlong(await db.TermLevels.Where(l => gone.Contains(l.EnrolmentId) || ids.Contains(l.EnrolmentId) && termIds.Contains(l.TermId)).ToListAsync(ct),
            l => (l.GradeSubjectId, l.TermId, l.Period));
        if (gone.Length == 0)
        {
            return;
        }

        foreach (YearResult result in await db.YearResults.Where(r => gone.Contains(r.EnrolmentId)).ToListAsync(ct))
        {
            result.GoAlongTo(enrolment.Id);
        }

        await db.SaveChangesAsync(ct);
        db.Enrolments.RemoveRange(replaced);

        // Two entries can have the same place on the new one, for example when a mark was entered again in the group after a move. The first of the others counts.
        void GoAlong<TEntry, TPlace>(List<TEntry> entries, Func<TEntry, TPlace> place)
            where TEntry : ScoreEntryBase
        {
            foreach (IGrouping<TPlace, TEntry> same in entries.OrderBy(e => Array.IndexOf(ids, e.EnrolmentId)).GroupBy(place))
            {
                same.First().GoAlongTo(enrolment.Id);
                db.RemoveRange(same.Skip(1));
            }
        }
    }
}
