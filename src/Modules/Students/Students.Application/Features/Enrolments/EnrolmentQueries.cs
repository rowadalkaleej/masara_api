using Students.Domain.Enrolments;

namespace Students.Application.Features.Enrolments;

internal static class EnrolmentQueries
{
    /// <summary>The enrolments that run, or ran to the end of their year: who is in a grade, or was there when the year ended.</summary>
    public static IQueryable<Enrolment> RunningOrCompleted(this IQueryable<Enrolment> rows) =>
        rows.Where(e => e.Status == EnrolmentStatus.Enrolled || e.Status == EnrolmentStatus.Completed);

    /// <summary>Of the enrolments of one student in one year, the one that says where they are, or were at the end of it: the one that runs or ran to the end
    /// of the year, else the one that was made last. Not the one with the latest first term: in data from before, a transfer can have started before an enrolment that had ended.</summary>
    public static Enrolment LastOfYear(this IEnumerable<Enrolment> ofStudentAndYear) => ofStudentAndYear.LastFirst().First();

    /// <summary>The one of <see cref="LastOfYear"/> first, and then the others from the one that was made last.</summary>
    public static IEnumerable<Enrolment> LastFirst(this IEnumerable<Enrolment> ofStudentAndYear) =>
        ofStudentAndYear.OrderByDescending(e => e.Status is EnrolmentStatus.Enrolled or EnrolmentStatus.Completed)
            .ThenByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id);

    /// <summary>Whether the enrolment covers a term from <paramref name="fromSequence"/> on: it has no last term, or that one is not before it.</summary>
    /// <param name="sequence">Of each term of the year.</param>
    public static bool CoversATermFrom(this Enrolment enrolment, int fromSequence, IReadOnlyDictionary<Guid, int> sequence) =>
        enrolment.EndTermId is not { } end || sequence.GetValueOrDefault(end, int.MaxValue) >= fromSequence;
}
