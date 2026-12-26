using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Sections;
using Students.Contracts;

namespace Diagnosis.Application.Features.Sections;

/// <summary>"The student's age" of a diagnosis section: in whole months on the day its educational diagnosis started, so it
/// stays the same while the section is filled. An approved diagnosis keeps the age it was approved with.</summary>
internal sealed class StudentAgeReads(IStudentDirectory students, TodayReads today)
{
    public async Task<int> InMonthsAsync(EducationalDiagnosis diagnosis, CancellationToken ct) =>
        diagnosis.ApprovedAgeInMonths ?? await InMonthsAsync(diagnosis, (await students.GetAsync([diagnosis.StudentId], ct)).Single(), ct);

    public async Task<int> InMonthsAsync(EducationalDiagnosis diagnosis, StudentSummary student, CancellationToken ct) =>
        diagnosis.ApprovedAgeInMonths
            ?? StudentAge.InMonths(student.DateOfBirth, await today.InBranchAsync(student.BranchId, diagnosis.StartedAt, ct));
}
