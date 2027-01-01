using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Students;
using Students.Contracts.Erasure;
using Students.Domain;
using Students.Domain.Erasure;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

internal sealed class ErasureHoldReads(StudentsDbContext db, IUserDirectory users)
{
    /// <summary>Those that stand, the oldest first.</summary>
    public async Task<IReadOnlyList<ErasureHoldItem>> OpenAsync(Guid? studentId, CancellationToken ct)
    {
        var rows = await db.ErasureHolds.AsNoTracking().Where(h => h.LiftedAt == null && (studentId == null || h.StudentId == studentId))
            .Join(db.Students, h => h.StudentId, s => s.Id, (h, s) => new { Hold = h, s.FullNameAr, s.FullNameEn, s.StudentNumber, s.BranchId, s.Status })
            .OrderBy(x => x.Hold.PlacedAt).ThenBy(x => x.Hold.Id).ToListAsync(ct);
        var names = (await users.GetManyAsync(rows.Select(x => x.Hold.PlacedBy).OfType<Guid>().Distinct(), ct)).ToDictionary(u => u.Id);
        return [.. rows.Select(x =>
        {
            UserSummary? placedBy = x.Hold.PlacedBy is { } by ? names.GetValueOrDefault(by) : null;
            return new ErasureHoldItem(
                x.Hold.Id, x.Hold.StudentId, x.FullNameAr, x.FullNameEn, x.StudentNumber, x.BranchId, x.Status.ToString(), x.Hold.Reason.ToString(), x.Hold.Note, x.Hold.PlacedAt,
                placedBy?.FullName, placedBy?.FullNameEn);
        })];
    }
}

internal sealed class ListErasureHoldsHandler(ErasureHoldReads reads) : IQueryHandler<ListErasureHoldsQuery, IReadOnlyList<ErasureHoldItem>>
{
    public async Task<Result<IReadOnlyList<ErasureHoldItem>>> HandleAsync(ListErasureHoldsQuery query, CancellationToken ct = default) =>
        Result.Success(await reads.OpenAsync(query.StudentId, ct));
}

internal sealed class PlaceErasureHoldValidator : AbstractValidator<PlaceErasureHoldCommand>
{
    public PlaceErasureHoldValidator()
    {
        RuleFor(c => c.Reason).Must(r => StudentMapping.TryParse(r, out HoldReason _)).WithErrorCode("validation.invalid");
        RuleFor(c => c.Note).MaximumLength(ErasureRequest.TextMaxLength);
    }
}

/// <summary>On any student, also one who is Active. It waits for an erasure that is running, and one that comes later waits for it.</summary>
internal sealed class PlaceErasureHoldHandler(StudentsDbContext db, ErasureHoldReads reads, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<PlaceErasureHoldCommand, ErasureHoldItem>
{
    public async Task<Result<ErasureHoldItem>> HandleAsync(PlaceErasureHoldCommand command, CancellationToken ct = default)
    {
        await db.LockStudentRowAsync(command.StudentId, ct);
        if (!await db.Students.AnyAsync(s => s.Id == command.StudentId, ct))
        {
            return StudentsErrors.StudentNotFound;
        }

        if (await db.ErasureHolds.AnyAsync(h => h.StudentId == command.StudentId && h.LiftedAt == null, ct))
        {
            return StudentsErrors.ErasureHoldStands;
        }

        db.ErasureHolds.Add(new ErasureHold
        {
            StudentId = command.StudentId,
            Reason = StudentMapping.Parse<HoldReason>(command.Reason),
            Note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim(),
            PlacedAt = clock.GetUtcNow(),
            PlacedBy = currentUser.UserId,
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (StudentReads.IsUniqueViolation(ex))
        {
            return StudentsErrors.ErasureHoldStands;
        }

        return (await reads.OpenAsync(command.StudentId, ct)).Single();
    }
}

internal sealed class LiftErasureHoldHandler(StudentsDbContext db, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<LiftErasureHoldCommand>
{
    public async Task<Result> HandleAsync(LiftErasureHoldCommand command, CancellationToken ct = default)
    {
        await db.LockStudentRowAsync(command.StudentId, ct);
        if (await db.ErasureHolds.SingleOrDefaultAsync(h => h.StudentId == command.StudentId && h.LiftedAt == null, ct) is not { } hold)
        {
            return StudentsErrors.ErasureHoldNotFound;
        }

        hold.Lift(currentUser.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
