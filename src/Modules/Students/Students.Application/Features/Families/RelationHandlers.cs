using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Scope;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Students;
using Students.Contracts;
using Students.Contracts.Families;
using Students.Domain;
using Students.Domain.Families;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Families;

/// <summary>The manager's relations view: guardians, family, brothers and sisters (S10 limits other branches).</summary>
internal sealed class GetStudentRelationsHandler(StudentsDbContext db, StudentAccess access, FamilyReads reads)
    : IQueryHandler<GetStudentRelationsQuery, StudentRelations>
{
    public async Task<Result<StudentRelations>> HandleAsync(GetStudentRelationsQuery query, CancellationToken ct = default)
    {
        if (await access.FindAsync(query.StudentId, StudentsPermissions.RelationsView, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        FamilyDetails? family = student.FamilyId is { } id && await db.Families.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) is { } f
            ? await reads.FamilyAsync(f, ct)
            : null;
        return new StudentRelations(await reads.GuardiansAsync(student.Id, ct), family, await reads.SiblingsAsync(student, ct));
    }
}

internal sealed class AddSiblingHandler(StudentsDbContext db, StudentAccess access, FamilyReads reads, TimeProvider clock)
    : ICommandHandler<AddSiblingCommand, IReadOnlyList<SiblingItem>>
{
    public async Task<Result<IReadOnlyList<SiblingItem>>> HandleAsync(AddSiblingCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.StudentId, StudentsPermissions.RelationsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (command.OtherStudentId == student.Id
            || await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.OtherStudentId, ct) is not { } other)
        {
            return StudentsErrors.SiblingInvalid;
        }

        var link = StudentRelative.Between(student.Id, other.Id, clock.GetUtcNow());
        if (student.FamilyId is not null && student.FamilyId == other.FamilyId
            || await db.Relatives.AnyAsync(r => r.StudentId == link.StudentId && r.RelativeStudentId == link.RelativeStudentId, ct))
        {
            return StudentsErrors.AlreadySiblings;
        }

        db.Relatives.Add(link);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id, "siblings"));
        await db.SaveChangesAsync(ct);
        return Result.Success(await reads.SiblingsAsync(student, ct));
    }
}

internal sealed class RemoveSiblingHandler(StudentsDbContext db, StudentAccess access, TimeProvider clock) : ICommandHandler<RemoveSiblingCommand>
{
    public async Task<Result> HandleAsync(RemoveSiblingCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.StudentId, StudentsPermissions.RelationsManage, ct) is null)
        {
            return StudentsErrors.StudentNotFound;
        }

        var key = StudentRelative.Between(command.StudentId, command.OtherStudentId, DateTimeOffset.MinValue);
        if (await db.Relatives.SingleOrDefaultAsync(r => r.StudentId == key.StudentId && r.RelativeStudentId == key.RelativeStudentId, ct) is not { } row)
        {
            return StudentsErrors.SiblingNotFound;
        }

        db.Relatives.Remove(row);
        await db.KeepFileChangeAsync(row.StudentId, clock.GetUtcNow(), ct);
        await db.KeepFileChangeAsync(row.RelativeStudentId, clock.GetUtcNow(), ct);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), command.StudentId, "siblings"));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetFamilyHandler(StudentsDbContext db, FamilyReads reads) : IQueryHandler<GetFamilyQuery, FamilyDetails>
{
    public async Task<Result<FamilyDetails>> HandleAsync(GetFamilyQuery query, CancellationToken ct = default) =>
        await db.Families.AsNoTracking().SingleOrDefaultAsync(f => f.Id == query.Id, ct) is { } family
        && await reads.CanReachFamilyAsync(family.Id, StudentsPermissions.RelationsView, ct)
            ? await reads.FamilyAsync(family, ct)
            : StudentsErrors.FamilyNotFound;
}

internal sealed class NameFamiliesHandler(StudentsDbContext db, IScopeContext scope) : IQueryHandler<NameFamiliesQuery, IReadOnlyList<FamilyName>>
{
    public async Task<Result<IReadOnlyList<FamilyName>>> HandleAsync(NameFamiliesQuery query, CancellationToken ct = default)
    {
        Guid[] ids = [.. query.Ids.Distinct()];
        Guid[] branches = [.. await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.RelationsView, ct)];
        var children = await (
            from s in db.Students.AsNoTracking()
            join f in db.Families.AsNoTracking() on s.FamilyId equals f.Id
            where ids.Contains(f.Id) && branches.Contains(s.BranchId)
            orderby s.DateOfBirth, s.Id
            select new { f.Id, NameAr = s.NameAr.Family ?? s.FullNameAr, NameEn = s.NameEn.Family, f.FamilyCardNumber }).ToListAsync(ct);
        return children.DistinctBy(c => c.Id).Select(c => new FamilyName(c.Id, c.NameAr, c.NameEn, c.FamilyCardNumber)).ToList();
    }
}

internal sealed class UpdateFamilyHandler(StudentsDbContext db, FamilyReads reads) : ICommandHandler<UpdateFamilyCommand, FamilyDetails>
{
    public async Task<Result<FamilyDetails>> HandleAsync(UpdateFamilyCommand command, CancellationToken ct = default)
    {
        if (await db.Families.SingleOrDefaultAsync(f => f.Id == command.Id, ct) is not { } family
            || !await reads.CanReachFamilyAsync(family.Id, StudentsPermissions.RelationsManage, ct))
        {
            return StudentsErrors.FamilyNotFound;
        }

        if (command.ExpectedVersion is { } v && v != family.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        FamilyInput i = command.Input;
        if (i.HeadUserId is { } head && !await db.Guardians.AnyAsync(g => g.UserId == head
                && db.Students.Any(s => s.Id == g.StudentId && s.FamilyId == family.Id), ct))
        {
            return StudentsErrors.FamilyHeadInvalid;
        }

        string? card = string.IsNullOrWhiteSpace(i.FamilyCardNumber) ? null : i.FamilyCardNumber.Trim();
        if (card is not null && await db.Families.AnyAsync(f => f.FamilyCardNumber == card && f.Id != family.Id, ct))
        {
            return StudentsErrors.FamilyCardTaken;
        }

        family.Update(card, i.HeadUserId, i.Address.ToAddress(), i.MembersCount, i.SonsCount, i.DaughtersCount, i.HousingType, i.IncomeLevel,
            i.ParentsRelated, i.ParentsRelationText, i.HasFamilyProblems);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (StudentReads.IsUniqueViolation(ex))
        {
            return StudentsErrors.FamilyCardTaken;
        }

        return await reads.FamilyAsync(family, ct);
    }
}
