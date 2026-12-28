using Diagnosis.Contracts;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Diagnosis.Application.Features;

/// <summary>The names of students and users, read once for all the records of a response.</summary>
internal sealed class PeopleReads(IStudentDirectory students, IUserDirectory users)
{
    public async Task<IReadOnlyDictionary<Guid, DiagnosisStudent>> StudentsAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await students.GetAsync(ids, ct)).ToDictionary(
            s => s.Id, NameOf);

    public static DiagnosisStudent NameOf(StudentSummary s) => new(s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, s.Status, s.BranchId);

    /// <summary>Without those whose account was erased: a guardian who was taken off the student can have sent, answered or opened something here.</summary>
    public async Task<IReadOnlyDictionary<Guid, DiagnosisActor>> ActorsAsync(IEnumerable<Guid?> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids.OfType<Guid>(), ct)).ToDictionary(u => u.Id, u => new DiagnosisActor(u.Id, u.FullName, u.FullNameEn));
}
