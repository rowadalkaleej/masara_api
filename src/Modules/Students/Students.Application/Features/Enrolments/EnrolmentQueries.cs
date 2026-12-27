using Students.Domain.Enrolments;

namespace Students.Application.Features.Enrolments;

internal static class EnrolmentQueries
{
    /// <summary>The enrolments that run, or ran to the end of their year: who is in a grade, or was there when the year ended.</summary>
    public static IQueryable<Enrolment> RunningOrCompleted(this IQueryable<Enrolment> rows) =>
        rows.Where(e => e.Status == EnrolmentStatus.Enrolled || e.Status == EnrolmentStatus.Completed);
}
