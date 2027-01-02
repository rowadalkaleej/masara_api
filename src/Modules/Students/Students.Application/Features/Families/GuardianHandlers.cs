using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Scope;
using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;
using Students.Application.Features.MyChildren;
using Students.Application.Features.Students;
using Students.Contracts;
using Students.Contracts.Families;
using Students.Domain;
using Students.Domain.Families;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Families;

/// <param name="HasToBeSynced">The caller has to call <see cref="GuardianWrites.SyncAccessAsync"/> for them, together with the others it linked.</param>
internal sealed record LinkedGuardian(StudentGuardian Guardian, bool HasToBeSynced);

/// <summary>
/// The guardian rules (students plan F4, S6): exactly one primary guardian per student (the first one linked, or
/// the one chosen; choosing another moves the flag), at least one guardian with access, and a parent's sign-in
/// (the Parent role) follows whether any of their links has access (R1 placeholder: removed when none has).
/// </summary>
internal sealed class GuardianWrites(StudentsDbContext db, IParentAccounts accounts, TimeProvider clock)
{
    /// <summary>Links a guardian (an existing user, or a parent account found or created from <c>Parent</c>) to the
    /// student with the primary and access rules (F4, S6). Used when a guardian is added and when a student is
    /// registered with its guardians in one request (review fix).</summary>
    public async Task<Result<LinkedGuardian>> LinkAsync(Student student, NewGuardianInput input, CancellationToken ct)
    {
        GuardianLinkInput link = input.Link ?? new GuardianLinkInput(null);
        GuardianRelation relation = RelationOf(link);
        bool wantsAccess = link.IsAlive && (link.HasAccess || !GuardianRelations.IsParent(relation));
        if (!wantsAccess && !await db.Guardians.AnyAsync(g => g.StudentId == student.Id && g.HasAccess, ct))
        {
            return StudentsErrors.AccessRequired;
        }

        // While a suspension stands nobody is invited or told: lifting it does that.
        bool isSuspended = await db.Suspensions.AnyAsync(s => s.StudentId == student.Id && s.EndedAt == null, ct);
        bool givesAccess = wantsAccess && !isSuspended;
        ParentAccount? parent;
        bool created = false;
        if (input.UserId is { } userId)
        {
            parent = (await accounts.GetManyAsync([userId], ct)).SingleOrDefault();
            if (parent is null)
            {
                return StudentsErrors.ParentNotFound;
            }
        }
        else if (input.Parent is { } account)
        {
            parent = await accounts.FindAsync(account.NationalId, account.Phone, account.Email, ct);
            if (parent is not null && !string.IsNullOrWhiteSpace(account.NationalId) && parent.NationalId is { } known
                && !string.Equals(known, account.NationalId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return StudentsErrors.ContactMismatch;
            }

            if (parent is null)
            {
                Result<ParentAccount> made = await accounts.CreateAsync(account, givesAccess, ct);
                if (made.IsFailure)
                {
                    return made.Error;
                }

                parent = made.Value!;
                created = true;
            }
        }
        else
        {
            return StudentsErrors.ParentRequired;
        }

        if (await db.Guardians.AnyAsync(g => g.StudentId == student.Id && g.UserId == parent.Id, ct))
        {
            return StudentsErrors.AlreadyLinked;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var guardian = StudentGuardian.Link(student.Id, parent.Id, now);
        await JoinFamilyAsync(student, parent.Id, relation, now, ct);
        if (!isSuspended)
        {
            db.Outbox().Enqueue(new ParentLinked(Guid.CreateVersion7(), now, student.Id, parent.Id, wantsAccess));
        }

        Result<StudentGuardian> saved = await ApplyAsync(student, guardian, link, isNew: true, ct);
        return saved.IsFailure ? saved.Error : new LinkedGuardian(guardian, HasToBeSynced: !created || !givesAccess);
    }

    /// <summary>Review fix (S-AC-17): a student is made active only with a primary guardian, and with at least one
    /// guardian who has access.</summary>
    public async Task<bool> HasRequiredGuardiansAsync(Guid studentId, CancellationToken ct) =>
        await db.Guardians.AnyAsync(g => g.StudentId == studentId && g.IsPrimary, ct)
        && await db.Guardians.AnyAsync(g => g.StudentId == studentId && g.HasAccess, ct);

    public static GuardianRelation RelationOf(GuardianLinkInput link) => StudentMapping.Parse<GuardianRelation>(link.Relation);

    public async Task<Result<StudentGuardian>> ApplyAsync(Student student, StudentGuardian guardian, GuardianLinkInput link, bool isNew, CancellationToken ct)
    {
        List<StudentGuardian> others = await db.Guardians.Where(g => g.StudentId == student.Id && g.Id != guardian.Id).ToListAsync(ct);
        int priority = link.Priority ?? (isNew ? others.Select(o => o.Priority).DefaultIfEmpty(0).Max() + 1 : guardian.Priority);
        bool makePrimary = link.IsPrimary || others.Count == 0;
        if (!makePrimary && guardian.IsPrimary)
        {
            return StudentsErrors.PrimaryRequired;
        }

        guardian.Set(RelationOf(link), link.RelationOther, link.KinshipDegree, link.HasAccess, link.IsLegalGuardian, link.IsEmergencyContact,
            link.LivesWithStudent, link.IsAlive, priority);
        if (!guardian.HasAccess && !others.Any(o => o.HasAccess))
        {
            return StudentsErrors.AccessRequired;
        }

        StudentGuardian? previousPrimary = makePrimary ? others.SingleOrDefault(o => o.IsPrimary) : null;
        if (isNew)
        {
            db.Guardians.Add(guardian);
        }

        if (previousPrimary is null)
        {
            guardian.SetPrimary(makePrimary || guardian.IsPrimary);
            await db.SaveChangesAsync(ct);
            return guardian;
        }

        // The primary index is unique: clear the old flag before setting the new one (the command's transaction
        // holds both saves).
        previousPrimary.SetPrimary(false);
        guardian.SetPrimary(false);
        await db.SaveChangesAsync(ct);
        guardian.SetPrimary(true);
        await db.SaveChangesAsync(ct);
        return guardian;
    }

    /// <summary>The last lock of a command, after that of the student. Of two children whose status changes at once, the second command has to see what the first one did.
    /// A command gives all its guardians in one call, so that they are always taken in the order of their ids. Before their accounts are written.</summary>
    public Task LockAccessAsync(IEnumerable<Guid> userIds, CancellationToken ct) => db.Database.LockManyAsync("students.guardian_access", userIds, ct);

    /// <summary>Gives or removes the Parent role so it matches what each user sees (<see cref="ParentAccess.Links"/>): sign-in
    /// ends once every child has left (R1) or is suspended.</summary>
    public async Task SyncAccessAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        await LockAccessAsync(userIds, ct);
        List<Guid> seeing = await ParentAccess.Links(db).Where(g => userIds.Contains(g.UserId)).Select(g => g.UserId).Distinct().ToListAsync(ct);
        foreach (Guid userId in userIds.Distinct().Order())
        {
            _ = await accounts.SetAccessAsync(userId, seeing.Contains(userId), ct);
        }
    }

    /// <summary>Re-checks the access of every guardian of a student whose status changed.</summary>
    public async Task SyncStudentGuardiansAsync(Guid studentId, CancellationToken ct) =>
        await SyncAccessAsync(await db.Guardians.Where(g => g.StudentId == studentId && g.HasAccess).Select(g => g.UserId).ToListAsync(ct), ct);

    /// <summary>A student with no family joins the family of the parent's other children, or starts one.</summary>
    public async Task JoinFamilyAsync(Student student, Guid userId, GuardianRelation relation, DateTimeOffset now, CancellationToken ct)
    {
        if (student.FamilyId is not null)
        {
            return;
        }

        Guid? existing = await db.Guardians.Where(g => g.UserId == userId && g.StudentId != student.Id)
            .Join(db.Students, g => g.StudentId, s => s.Id, (g, s) => s.FamilyId)
            .FirstOrDefaultAsync(f => f != null, ct);
        if (existing is { } familyId)
        {
            student.SetFamily(familyId);
            return;
        }

        var family = Family.Start(GuardianRelations.IsParent(relation) ? userId : null, now);
        db.Families.Add(family);
        student.SetFamily(family.Id);
    }
}

internal sealed class ListGuardiansHandler(StudentAccess access, FamilyReads reads) : IQueryHandler<ListGuardiansQuery, IReadOnlyList<GuardianItem>>
{
    public async Task<Result<IReadOnlyList<GuardianItem>>> HandleAsync(ListGuardiansQuery query, CancellationToken ct = default) =>
        await access.FindViewableAsync(query.StudentId, ct) is null
            ? StudentsErrors.StudentNotFound
            : Result.Success(await reads.GuardiansAsync(query.StudentId, ct));
}

internal sealed class AddGuardianHandler(StudentsDbContext db, StudentAccess access, GuardianWrites writes, IParentAccounts accounts)
    : ICommandHandler<AddGuardianCommand, GuardianItem>
{
    public async Task<Result<GuardianItem>> HandleAsync(AddGuardianCommand command, CancellationToken ct = default)
    {
        // Whoever lifts a suspension at the same moment tells those who were linked before.
        await db.LockStudentStatusAsync(command.StudentId, ct);
        if (await access.FindAsync(command.StudentId, StudentsPermissions.ParentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        Result<LinkedGuardian> linked = await writes.LinkAsync(student, new NewGuardianInput(command.UserId, command.Parent, command.Link), ct);
        if (linked.IsFailure)
        {
            return linked.Error;
        }

        (StudentGuardian guardian, bool hasToBeSynced) = linked.Value!;
        if (hasToBeSynced)
        {
            await writes.SyncAccessAsync([guardian.UserId], ct);
        }

        return guardian.ToItem((await accounts.GetManyAsync([guardian.UserId], ct)).Single());
    }
}

internal sealed class UpdateGuardianHandler(
    StudentsDbContext db, StudentAccess access, GuardianWrites writes, IParentAccounts accounts, TimeProvider clock)
    : ICommandHandler<UpdateGuardianCommand, GuardianItem>
{
    public async Task<Result<GuardianItem>> HandleAsync(UpdateGuardianCommand command, CancellationToken ct = default)
    {
        await db.LockStudentStatusAsync(command.StudentId, ct);
        if (await access.FindAsync(command.StudentId, StudentsPermissions.ParentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (await db.Guardians.SingleOrDefaultAsync(g => g.StudentId == student.Id && g.UserId == command.UserId, ct) is not { } guardian)
        {
            return StudentsErrors.GuardianNotFound;
        }

        if (command.Parent is { } input)
        {
            await writes.LockAccessAsync([command.UserId], ct);
            Result<ParentAccount> updated = await accounts.UpdateAsync(command.UserId, input, command.ParentVersion, ct);
            if (updated.IsFailure)
            {
                return updated.Error;
            }
        }

        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id, "guardians"));
        Result<StudentGuardian> saved = await writes.ApplyAsync(student, guardian, command.Link, isNew: false, ct);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await writes.SyncAccessAsync([command.UserId], ct);
        return guardian.ToItem((await accounts.GetManyAsync([command.UserId], ct)).Single());
    }
}

internal sealed class RemoveGuardianHandler(StudentsDbContext db, StudentAccess access, GuardianWrites writes, TimeProvider clock)
    : ICommandHandler<RemoveGuardianCommand>
{
    public async Task<Result> HandleAsync(RemoveGuardianCommand command, CancellationToken ct = default)
    {
        await db.LockStudentStatusAsync(command.StudentId, ct);
        if (await access.FindAsync(command.StudentId, StudentsPermissions.ParentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        List<StudentGuardian> all = await db.Guardians.Where(g => g.StudentId == student.Id).OrderBy(g => g.Priority).ToListAsync(ct);
        if (all.SingleOrDefault(g => g.UserId == command.UserId) is not { } guardian)
        {
            return StudentsErrors.GuardianNotFound;
        }

        List<StudentGuardian> rest = [.. all.Where(g => g != guardian)];
        if (rest.Count == 0 && (student.Status == StudentStatus.Applicant || student.Status.IsAtTheSchool()))
        {
            return StudentsErrors.GuardianRequired;
        }

        if (rest.Count > 0 && !rest.Any(g => g.HasAccess))
        {
            return StudentsErrors.AccessRequired;
        }

        db.Guardians.Remove(guardian);
        await db.KeepFileChangeAsync(student.Id, clock.GetUtcNow(), ct);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id, "guardians"));
        if (guardian.IsPrimary && rest.Count > 0)
        {
            // The old row goes first, then the next guardian (legal guardians first) becomes primary.
            await db.SaveChangesAsync(ct);
            rest.OrderByDescending(g => g.IsLegalGuardian).ThenBy(g => g.Priority).First().SetPrimary(true);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        await writes.SyncAccessAsync([command.UserId], ct);
        return Result.Success();
    }
}

internal sealed class ListParentsHandler(StudentsDbContext db, IParentAccounts accounts) : IQueryHandler<ListParentsQuery, PageResponse<ParentListItem>>
{
    public async Task<Result<PageResponse<ParentListItem>>> HandleAsync(ListParentsQuery query, CancellationToken ct = default)
    {
        List<Guid> ids = await db.Guardians.Join(db.Students.Where(s => s.BranchId == query.BranchId), g => g.StudentId, s => s.Id, (g, s) => g.UserId)
            .Distinct().ToListAsync(ct);
        (int page, int size) = PageResponse<ParentListItem>.Normalize(query.Page, query.PageSize);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            int count = (await accounts.PageAsync(ids, query.Search, 0, 0, ct: ct)).Total;
            return PageResponse<ParentListItem>.Empty(page, size, count);
        }

        // Filtered, counted and paged in Identity's database (review fix): only the page's users are read.
        (IReadOnlyList<ParentAccount> pageRows, int total) = await accounts.PageAsync(ids, query.Search, skip, size, query.Sort, ct);
        Guid[] pageIds = [.. pageRows.Select(p => p.Id)];
        Dictionary<Guid, int> children = await db.Guardians.Where(g => pageIds.Contains(g.UserId)).GroupBy(g => g.UserId)
            .Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return new PageResponse<ParentListItem>(
            [.. pageRows.Select(p => new ParentListItem(p.Id, p.FullName, p.FullNameEn, p.Phone, p.Email, p.IsActive, p.HasParentRole, children.GetValueOrDefault(p.Id)))],
            page, size, total);
    }
}

internal sealed class FindParentHandler(IParentAccounts accounts) : IQueryHandler<FindParentQuery, ParentAccount>
{
    public async Task<Result<ParentAccount>> HandleAsync(FindParentQuery query, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(query.NationalId) && string.IsNullOrWhiteSpace(query.Phone) && string.IsNullOrWhiteSpace(query.Email)
            ? StudentsErrors.ParentNotFound
            : await accounts.FindAsync(query.NationalId, query.Phone, query.Email, ct) is { } parent ? parent : StudentsErrors.ParentNotFound;
}

internal sealed class GetParentHandler(StudentsDbContext db, IParentAccounts accounts, FamilyReads reads, IScopeContext scope)
    : IQueryHandler<GetParentQuery, ParentDetails>
{
    public async Task<Result<ParentDetails>> HandleAsync(GetParentQuery query, CancellationToken ct = default)
    {
        var links = await db.Guardians.AsNoTracking().Where(g => g.UserId == query.UserId)
            .Join(db.Students.AsNoTracking(), g => g.StudentId, s => s.Id, (g, s) => new { Guardian = g, Student = s })
            .ToListAsync(ct);
        if (!links.Any(l => l.Student.BranchId == query.BranchId)
            || (await accounts.GetManyAsync([query.UserId], ct)).SingleOrDefault() is not { } parent)
        {
            return StudentsErrors.ParentNotFound;
        }

        Dictionary<Guid, BranchSummary> branchOf = await reads.BranchesAsync(links.Select(l => l.Student.BranchId), ct);
        Dictionary<Guid, Education.Contracts.StructureSummary> grades = await reads.CurrentGradesAsync(links.Select(l => l.Student.Id), ct);
        List<ParentChild> children = [];
        foreach (var l in links.OrderBy(l => l.Student.DateOfBirth))
        {
            bool limited = !await scope.CanAccessBranchAsync(l.Student.BranchId, StudentsPermissions.StudentsView, ct);
            BranchSummary? branch = branchOf.GetValueOrDefault(l.Student.BranchId);
            children.Add(new ParentChild(l.Student.Id, l.Student.FullNameAr, l.Student.FullNameEn, l.Student.BranchId, branch?.NameAr, branch?.NameEn,
                l.Guardian.Relation.ToString(), l.Guardian.IsPrimary, l.Guardian.HasAccess, limited,
                grades.GetValueOrDefault(l.Student.Id)?.NameAr, grades.GetValueOrDefault(l.Student.Id)?.NameEn));
        }

        return new ParentDetails(parent, children);
    }
}
