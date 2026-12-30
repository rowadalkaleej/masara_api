using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Identity.Contracts;
using Identity.Contracts.Users;
using SharedKernel;
using Students.Contracts.Students;
using Students.Domain;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

internal sealed class ListStudentHistoryHandler(StudentsDbContext db, StudentAccess access, IVisibleUsers users)
    : IQueryHandler<ListStudentHistoryQuery, PageResponse<AuditEntry>>
{
    public async Task<Result<PageResponse<AuditEntry>>> HandleAsync(ListStudentHistoryQuery query, CancellationToken ct = default) =>
        await access.FindViewableAsync(query.StudentId, ct) is { } student && await access.CanAsync(student.BranchId, AuditPermissions.View, ct)
            ? await db.AuditOf<Student>(student.Id).ToHistoryAsync(query.Page, query.PageSize, ct).HidingActorsAsync(
                (ids, token) => users.AmongAsync(student.BranchId, ids, token), ct)
            : StudentsErrors.StudentNotFound;
}
