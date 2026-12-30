using Students.Domain.Enrolments;

namespace Students.Application.Features.Enrolments;

internal static class EnrolmentQueries
{
    /// <summary>The enrolments that run, or ran to the end of their year: who is in a grade, or was there when the year ended.</summary>
    public static IQueryable<Enrolment> RunningOrCompleted(this IQueryable<Enrolment> rows) =>
        rows.Where(e => e.Status == EnrolmentStatus.Enrolled || e.Status == EnrolmentStatus.Completed);

    /// <summary>Of the enrolments of one student in one year, the one that says where they are, or were at the end of it: the one that runs or ran to the end
    /// of the year, else the one that was made last. Not the one with the latest first term: a transfer can start before an enrolment that has ended.</summary>
    public static Enrolment LastOfYear(this IEnumerable<Enrolment> ofStudentAndYear) =>
        ofStudentAndYear.OrderByDescending(e => e.Status is EnrolmentStatus.Enrolled or EnrolmentStatus.Completed)
            .ThenByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).First();
}
