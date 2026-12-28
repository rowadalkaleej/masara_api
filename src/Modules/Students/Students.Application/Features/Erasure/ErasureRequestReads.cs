using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;
using Students.Contracts.Erasure;
using Students.Domain;
using Students.Domain.Erasure;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

internal sealed class ErasureRequestReads(StudentsDbContext db, IScopeContext scope, IUserDirectory users, SchoolDayReads days)
{
    /// <summary>Who decides reads all of them. Who records reads those of the students who are in their branches now, and so none of a student whose row is
    /// gone.</summary>
    public async Task<IQueryable<ErasureRequest>> VisibleAsync(CancellationToken ct)
    {
        IQueryable<ErasureRequest> all = db.ErasureRequests.AsNoTracking();
        if (await DecidesAsync(ct))
        {
            return all;
        }

        Guid[] branches = [.. await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.ErasureRequest, ct)];
        return all.Where(r => db.Students.Any(s => s.Id == r.StudentId && branches.Contains(s.BranchId)));
    }

    /// <summary>As it is in the database now: an erasure changes it without the tracked row.</summary>
    public async Task<ErasureRequestItem> ItemAsync(Guid id, CancellationToken ct) =>
        (await ItemsAsync([await db.ErasureRequests.AsNoTracking().SingleAsync(r => r.Id == id, ct)], ct)).Single();

    public async Task<IReadOnlyList<ErasureRequestItem>> ItemsAsync(IReadOnlyList<ErasureRequest> requests, CancellationToken ct)
    {
        bool decides = await DecidesAsync(ct);
        Guid[] ids = [.. requests.Select(r => r.StudentId).Distinct()];
        Dictionary<Guid, Student> students = await db.Students.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var names = (await users.GetManyAsync(
            requests.SelectMany(r => new[] { r.RecordedBy, r.ExtendedBy, r.DecidedBy }).OfType<Guid>().Distinct(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        string? NameOf(Guid? user) => user is { } id ? names.GetValueOrDefault(id) : null;

        List<ErasureRequestItem> items = [];
        foreach (ErasureRequest r in requests)
        {
            Student? s = students.GetValueOrDefault(r.StudentId);
            items.Add(new ErasureRequestItem(
                r.Id, r.StudentId, s?.FullNameAr, s?.FullNameEn, s?.StudentNumber, s?.BranchId, s?.Status.ToString(),
                r.AskedBy.ToString(), r.Name, r.Relation, r.Contact, r.GuardianshipProof, r.RecordedAt, NameOf(r.RecordedBy), r.DueOn,
                r.Decision is null ? r.DaysLeft(await days.TodayAsync(s?.BranchId, ct)) : null,
                r.ExtendedAt is { } extended
                    ? new ErasureExtensionItem(r.ExtensionDays!.Value, r.ExtensionReason, extended, NameOf(r.ExtendedBy), r.ExtensionTelling!.Value.ToString())
                    : null,
                r.Decision is { } decision
                    ? new ErasureDecisionItem(decision.ToString(), r.RefusalReason?.ToString(), decides ? r.DecisionNote : null, r.DecidedAt!.Value, NameOf(r.DecidedBy),
                        r.DecisionTelling!.Value.ToString())
                    : null));
        }

        return items;
    }

    private Task<bool> DecidesAsync(CancellationToken ct) => scope.HoldsOrganizationWideAsync(StudentsPermissions.ErasureDecide, ct);
}

internal sealed class ListErasureRequestsHandler(ErasureRequestReads reads) : IQueryHandler<ListErasureRequestsQuery, PageResponse<ErasureRequestItem>>
{
    /// <summary>What waits comes first, by its due day; then what was decided last.</summary>
    public async Task<Result<PageResponse<ErasureRequestItem>>> HandleAsync(ListErasureRequestsQuery query, CancellationToken ct = default)
    {
        IQueryable<ErasureRequest> rows = await reads.VisibleAsync(ct);
        if (query.Open is { } open)
        {
            rows = rows.Where(r => r.Decision == null == open);
        }

        if (query.StudentId is { } student)
        {
            rows = rows.Where(r => r.StudentId == student);
        }

        int total = await rows.CountAsync(ct);
        (int page, int size) = PageResponse<ErasureRequestItem>.Normalize(query.Page, query.PageSize);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<ErasureRequestItem>.Empty(page, size, total);
        }

        List<ErasureRequest> found = await rows.OrderBy(r => r.Decision != null).ThenBy(r => r.Decision == null ? r.DueOn : DateOnly.MaxValue)
            .ThenByDescending(r => r.DecidedAt).ThenBy(r => r.Id).Skip(skip).Take(size).ToListAsync(ct);
        return new PageResponse<ErasureRequestItem>(await reads.ItemsAsync(found, ct), page, size, total);
    }
}

internal sealed class GetErasureRequestHandler(ErasureRequestReads reads) : IQueryHandler<GetErasureRequestQuery, ErasureRequestItem>
{
    public async Task<Result<ErasureRequestItem>> HandleAsync(GetErasureRequestQuery query, CancellationToken ct = default) =>
        await (await reads.VisibleAsync(ct)).SingleOrDefaultAsync(r => r.Id == query.Id, ct) is { } request
            ? (await reads.ItemsAsync([request], ct)).Single()
            : StudentsErrors.ErasureRequestNotFound;
}

internal sealed class GetErasurePreviewHandler(StudentsDbContext db, ErasurePeriodReads periods) : IQueryHandler<GetErasurePreviewQuery, ErasurePreview>
{
    public async Task<Result<ErasurePreview>> HandleAsync(GetErasurePreviewQuery query, CancellationToken ct = default)
    {
        if (await db.ErasureRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == query.RequestId, ct) is not { } request)
        {
            return StudentsErrors.ErasureRequestNotFound;
        }

        if (request.Decision is not null)
        {
            return StudentsErrors.ErasureRequestDecided;
        }

        if (await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.StudentId, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        StudentKeeping keeping = await periods.OfAsync(student, ct);
        ErasureParts goes = ApproveErasureRequestHandler.PartsOf(keeping);
        bool medicalStays = !goes.HasFlag(ErasureParts.Medical);
        return new ErasurePreview(
            request.Id, student.Id, student.FullNameAr, student.FullNameEn, ErasureWrites.NamesOf(goes), ErasureWrites.NamesOf(ErasureParts.All & ~goes),
            medicalStays ? keeping.Until.Medical : null, medicalStays ? nameof(ErasureRefusal.LawSetsPeriod) : null, ErasureWrites.BackupExpiresOn(keeping.Today),
            student.Status == StudentStatus.Active, await db.ErasureHolds.AnyAsync(h => h.StudentId == student.Id && h.LiftedAt == null, ct));
    }
}
