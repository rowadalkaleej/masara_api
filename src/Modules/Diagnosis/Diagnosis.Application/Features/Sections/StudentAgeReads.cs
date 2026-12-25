using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Sections;
using Students.Contracts;

namespace Diagnosis.Application.Features.Sections;

/// <summary>"The student's age" of a diagnosis section: in whole months on the day its educational diagnosis started, so it
/// stays the same while the section is filled.</summary>
internal sealed class StudentAgeReads(IStudentDirectory students, TodayReads today)
{
    public async Task<int> InMonthsAsync(EducationalDiagnosis diagnosis, CancellationToken ct)
    {
        StudentSummary student = (await students.GetAsync([diagnosis.StudentId], ct)).Single();
        return StudentAge.InMonths(student.DateOfBirth, await today.InBranchAsync(student.BranchId, diagnosis.StartedAt, ct));
    }
}
