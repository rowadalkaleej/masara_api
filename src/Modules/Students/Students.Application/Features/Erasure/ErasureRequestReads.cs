using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Identity.Contracts.Parents;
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

internal sealed class ErasureRequestReads(
    StudentsDbContext db, IScopeContext scope, IUserDirectory users, IVisibleUsers visible, ILinkedGuardians guardians, SchoolDayReads days)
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

    /// <summary>Who decides is told of everybody, also when the row of the student is gone. Who records is told by the rule of <see cref="IVisibleUsers"/>, in the
    /// branch where the student is now.</summary>
    public async Task<IReadOnlyList<ErasureRequestItem>> ItemsAsync(IReadOnlyList<ErasureRequest> requests, CancellationToken ct)
    {
        bool decides = await DecidesAsync(ct);
        Guid[] ids = [.. requests.Select(r => r.StudentId).Distinct()];
        Dictionary<Guid, Student> students = await db.Students.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        ILookup<Guid?, Guid> people = requests.SelectMany(r => PeopleOf(r).Select(id => (Branch: students.GetValueOrDefault(r.StudentId)?.BranchId, Id: id)))
            .Distinct().ToLookup(p => p.Branch, p => p.Id);
        Dictionary<Guid, IReadOnlySet<Guid>>? known = decides ? null : await KnownAsync(people, ct);
        var names = (await users.GetManyAsync(known?.Values.SelectMany(k => k).Distinct() ?? people.SelectMany(p => p).Distinct(), ct))
            .ToDictionary(u => u.Id, u => u.FullName);

        List<ErasureRequestItem> items = [];
        foreach (ErasureRequest r in requests)
        {
            Student? s = students.GetValueOrDefault(r.StudentId);
            (string? recordedBy, bool isRecordedByHidden) = NameOf(r.RecordedBy, s?.BranchId);
            (string? extendedBy, bool isExtendedByHidden) = NameOf(r.ExtendedBy, s?.BranchId);
            (string? decidedBy, bool isDecidedByHidden) = NameOf(r.DecidedBy, s?.BranchId);
            items.Add(new ErasureRequestItem(
                r.Id, r.StudentId, s?.FullNameAr, s?.FullNameEn, s?.StudentNumber, s?.BranchId, s?.Status.ToString(),
                r.AskedBy.ToString(), r.Name, r.Relation, r.Contact, r.GuardianshipProof, r.RecordedAt, recordedBy, r.DueOn,
                r.Decision is null ? r.DaysLeft(await days.TodayAsync(s?.BranchId, ct)) : null,
                r.ExtendedAt is { } extended
                    ? new ErasureExtensionItem(r.ExtensionDays!.Value, r.ExtensionReason, extended, extendedBy, r.ExtensionTelling!.Value.ToString(), isExtendedByHidden)
                    : null,
                r.Decision is { } decision
                    ? new ErasureDecisionItem(decision.ToString(), r.RefusalReason?.ToString(), decides ? r.DecisionNote : null, r.DecidedAt!.Value, decidedBy,
                        r.DecisionTelling!.Value.ToString(), isDecidedByHidden)
                    : null,
                isRecordedByHidden));
        }

        return items;

        (string? Name, bool IsHidden) NameOf(Guid? user, Guid? branch) =>
            user is not { } id ? (null, false)
            : (known is null || branch is { } b && known[b].Contains(id)) && names.TryGetValue(id, out string? name) ? (name, false)
            : (null, true);
    }

    private static IEnumerable<Guid> PeopleOf(ErasureRequest request) => new[] { request.RecordedBy, request.ExtendedBy, request.DecidedBy }.OfType<Guid>();

    /// <summary>For each branch that a student of a request is in now, whom the caller may be told of there. Asked once for each branch.</summary>
    private async Task<Dictionary<Guid, IReadOnlySet<Guid>>> KnownAsync(ILookup<Guid?, Guid> people, CancellationToken ct)
    {
        IReadOnlySet<Guid> parents = await guardians.AmongAsync(people.SelectMany(p => p).Distinct(), ct);
        Dictionary<Guid, IReadOnlySet<Guid>> known = [];
        foreach (IGrouping<Guid?, Guid> inBranch in people)
        {
            if (inBranch.Key is { } branch)
            {
                known[branch] = await visible.AmongAsync(branch, [.. inBranch], parents, ct);
            }
        }

        return known;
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
            student.Status.IsAtTheSchool(), await db.ErasureHolds.AnyAsync(h => h.StudentId == student.Id && h.LiftedAt == null, ct));
    }
}
