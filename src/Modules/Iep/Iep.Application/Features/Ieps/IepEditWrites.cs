using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>An IEP that the caller may change, in a status in which it changes.</summary>
internal sealed record IepToChange(IndividualPlan Iep, StudentIepRights Rights);

/// <summary>The way of every edit of an IEP: who may do it and in which status, its line in the history, and the event that tells
/// the care team.</summary>
internal sealed class IepEditWrites(IepDbContext db, IepAccess access, IepReads ieps, ICurrentUser user, TimeProvider clock)
{
    public Guid UserId => user.UserId ?? Guid.Empty;

    /// <summary>The IEP with its objectives and present levels, read after the lock of its student's IEPs.</summary>
    /// <param name="unlessDraft">The refusal when only a Draft may change so; null when an Active IEP may too.</param>
    public Task<Result<IepToChange>> FindAsync(Guid id, uint? expectedVersion, CancellationToken ct, Error? unlessDraft = null) =>
        FindAsync(id, expectedVersion, rights => rights.Right == IepRight.Change ? null : IepErrors.IepSupervisorOnly, ct, unlessDraft);

    /// <summary>The same for what others than a Supervisor may do too.</summary>
    /// <param name="refusal">Why a reader of the IEP is refused; null when they are not.</param>
    public async Task<Result<IepToChange>> FindAsync(
        Guid id, uint? expectedVersion, Func<StudentIepRights, Error?> refusal, CancellationToken ct, Error? unlessDraft = null)
    {
        StudentIepRights rights = await access.ToIepAsync(id, ct);
        if (rights.Right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        if (refusal(rights) is { } refused)
        {
            return refused;
        }

        await db.Database.LockAsync(IepLocks.Student, rights.Student!.Id, ct);
        IndividualPlan iep = await db.Ieps.Include(i => i.Objectives).Include(i => i.PresentLevels).AsSplitQuery().SingleAsync(i => i.Id == id, ct);
        if (unlessDraft is not null && iep.Status != IepStatus.Draft)
        {
            return unlessDraft;
        }

        return !iep.IsOpen ? IepErrors.IepNotOpen
            : expectedVersion is { } expected && expected != iep.Version ? ConcurrencyErrors.Conflict
            : new IepToChange(iep, rights);
    }

    /// <summary>Saves an edit that changed something. Without changes there is nothing to save or to tell.</summary>
    public async Task<IepItem> SaveAsync(
        IepToChange found, IepHistoryKind kind, Func<IndividualPlan, DateTimeOffset, IReadOnlyList<IepChange>> edit, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyList<IepChange> changes = edit(found.Iep, now);
        return changes.Count > 0 ? await SaveAsync(found, kind, changes, now, ct) : await ItemAsync(found, ct);
    }

    /// <summary>Saves an edit, with its line in the history and its event.</summary>
    public async Task<IepItem> SaveAsync(IepToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, DateTimeOffset now, CancellationToken ct)
    {
        db.History.Add(IepHistoryEntry.Of(found.Iep.Id, kind, changes, UserId, now));
        db.Outbox().Enqueue(new IepEdited(Guid.CreateVersion7(), now, found.Iep.Id, found.Iep.StudentId, UserId));
        await db.SaveChangesAsync(ct);
        return await ItemAsync(found, ct);
    }

    public Task<IepItem> ItemAsync(IepToChange found, CancellationToken ct) => ieps.ItemAsync(found.Iep.Id, found.Rights, ct);
}
