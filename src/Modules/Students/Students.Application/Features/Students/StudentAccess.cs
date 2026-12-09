using BuildingBlocks.Scope;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

/// <summary>
/// Who may see or change a student: the permission held in the student's branch. Outside it the student does not
/// exist for the caller (404), as for branch-scoped messages.
/// </summary>
internal sealed class StudentAccess(StudentsDbContext db, IScopeContext scope)
{
    /// <summary>The student, tracked, when the caller holds <paramref name="permission"/> in its branch.</summary>
    public async Task<Student?> FindAsync(Guid id, string permission, CancellationToken ct)
    {
        Student? student = await db.Students.SingleOrDefaultAsync(s => s.Id == id, ct);
        return student is not null && await scope.CanAccessBranchAsync(student.BranchId, permission, ct) ? student : null;
    }

    /// <summary>The student, tracked, when the caller may view it: <c>students.view</c> in its branch.</summary>
    public async Task<Student?> FindViewableAsync(Guid id, CancellationToken ct)
    {
        Student? student = await db.Students.SingleOrDefaultAsync(s => s.Id == id, ct);
        return student is not null && await CanViewAsync(student, ct) ? student : null;
    }

    public Task<bool> CanViewAsync(Student student, CancellationToken ct) =>
        scope.CanAccessBranchAsync(student.BranchId, StudentsPermissions.StudentsView, ct);

    public Task<bool> CanAsync(Guid branchId, string permission, CancellationToken ct) =>
        scope.CanAccessBranchAsync(branchId, permission, ct);
}
