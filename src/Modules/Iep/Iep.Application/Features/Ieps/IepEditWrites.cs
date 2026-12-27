using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Events;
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
/// <param name="Objective">The one that is edited; null when the edit is about something else.</param>
internal sealed record IepToChange(IndividualPlan Iep, StudentIepRights Rights, IepObjective? Objective = null);

/// <summary>An objective that the caller may change, in a status in which it changes.</summary>
internal sealed record ObjectiveToChange(IepToChange In, IepObjective Objective)
{
    public IndividualPlan Iep => In.Iep;
}

/// <summary>A consultation that the caller may correct, on an IEP that is open.</summary>
internal sealed record ConsultationToCorrect(IepToChange In, IepConsultation Entry);

internal static class IepParts
{
    /// <summary>With everything that the IEP decides about itself, but for the objectives, which each caller includes as it needs
    /// them.</summary>
    public static IQueryable<IndividualPlan> WithParts(this IQueryable<IndividualPlan> ieps) =>
        ieps.Include(i => i.Goals).Include(i => i.Points).Include(i => i.PresentLevels).Include(i => i.SessionForms)
            .Include(i => i.Behaviours).ThenInclude(b => b.Strategies).Include(i => i.Transition!.Actions).Include(i => i.FamilyPractices)
            .Include(i => i.Consultations).AsSplitQuery();
}

/// <summary>What every change of an IEP leaves behind, whoever makes it.</summary>
internal sealed class IepHistoryWrites(IepDbContext db)
{
    /// <summary>The line in the history, and the event that tells the care team and handles what was asked for.</summary>
    /// <param name="by">Null when the system did it.</param>
    public void Record(IndividualPlan iep, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Guid? by, DateTimeOffset now)
    {
        db.History.Add(IepHistoryEntry.Of(iep.Id, kind, changes, by, now));
        db.Outbox().Enqueue(new IepEdited(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, by));
    }
}

/// <summary>The way of every edit of an IEP: who may do it and in which status, its line in the history, and the event that tells
/// the care team.</summary>
internal sealed class IepEditWrites(
    IepDbContext db, IepAccess access, IepReads ieps, IepHistoryWrites history, ICurrentUser user, TimeProvider clock)
{
    public Guid UserId => user.UserId ?? Guid.Empty;

    /// <summary>Goes out with the edit that is saved next, for whom it concerns beside the care team.</summary>
    public void Tell(IIntegrationEvent also) => db.Outbox().Enqueue(also);

    /// <summary>The IEP with its parts, read after the lock of its student's IEPs, for who may change any part of it.</summary>
    /// <param name="unlessDraft">The refusal when only a Draft may change so; null when an Active IEP may too.</param>
    public Task<Result<IepToChange>> FindAsync(Guid id, uint? expectedVersion, CancellationToken ct, Error? unlessDraft = null) =>
        FindForAsync(id, expectedVersion, r => r.Right == IepRight.Change, null, ct, unlessDraft);

    /// <summary>The same for an edit that an IEP which ended allows too.</summary>
    public async Task<Result<IepToChange>> FindAlsoEndedAsync(Guid id, uint? expectedVersion, CancellationToken ct)
    {
        StudentIepRights rights = await access.ToIepAsync(id, ct);
        return RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal ? refusal
            : await LoadAsync(id, rights, ct) is { } found ? InVersion(found, expectedVersion) : IepErrors.IepNotFound;
    }

    /// <summary>The same for who may add an objective.</summary>
    public Task<Result<IepToChange>> FindToAddObjectiveAsync(Guid id, uint? expectedVersion, CancellationToken ct) =>
        FindForAsync(id, expectedVersion, r => r.MayAddObjective, null, ct);

    /// <summary>The same for who may suggest something for it.</summary>
    public Task<Result<IepToChange>> FindToSuggestAsync(Guid id, uint? expectedVersion, CancellationToken ct) =>
        FindForAsync(id, expectedVersion, r => r.MaySuggest, IepErrors.SuggestCareTeamOnly, ct);

    /// <summary>The same for who may log a consultation on it.</summary>
    public Task<Result<IepToChange>> FindToAddConsultationAsync(Guid id, uint? expectedVersion, CancellationToken ct) =>
        FindForAsync(id, expectedVersion, r => r.MayAddConsultation, IepErrors.ConsultationCareTeamOnly, ct);

    /// <summary>A consultation of the IEP, for who may correct it: a Supervisor, or who added it.</summary>
    public async Task<Result<ConsultationToCorrect>> FindConsultationAsync(Guid id, Guid consultationId, uint? expectedVersion, CancellationToken ct)
    {
        StudentIepRights rights = await access.ToIepAsync(id, ct);
        if (RefusalOf(rights, rights.MayAddConsultation) is { } refusal)
        {
            return refusal;
        }

        if (await LoadAsync(id, rights, ct) is not { } found)
        {
            return IepErrors.IepNotFound;
        }

        IepConsultation? entry = found.Iep.Consultations.SingleOrDefault(c => c.Id == consultationId);
        if (entry is not null && !rights.MayCorrect(entry))
        {
            return IepErrors.ConsultationNotYours;
        }

        Result<IepToChange> open = Open(found, expectedVersion, null);
        return open.IsFailure ? open.Error : entry is null ? IepErrors.ConsultationNotFound : new ConsultationToCorrect(found, entry);
    }

    /// <summary>The same for who may write a view of their own in a review.</summary>
    public Task<Result<IepToChange>> FindToWriteReviewViewAsync(Guid id, uint? expectedVersion, CancellationToken ct) =>
        FindForAsync(id, expectedVersion, r => r.MayWriteReviewView, IepErrors.ReviewViewCareTeamOnly, ct);

    /// <summary>An objective of the IEP that is not Stopped or Mastered, for who may change it.</summary>
    /// <param name="supervisorOnly">Who is responsible for the objective may not do this.</param>
    public async Task<Result<ObjectiveToChange>> FindObjectiveAsync(Guid id, Guid objectiveId, uint? expectedVersion, bool supervisorOnly, CancellationToken ct)
    {
        StudentIepRights rights = await access.ToIepAsync(id, ct);
        if (RefusalOf(rights, supervisorOnly ? rights.Right == IepRight.Change : rights.MayAddObjective) is { } refusal)
        {
            return refusal;
        }

        if (await LoadAsync(id, rights, ct) is not { } found)
        {
            return IepErrors.IepNotFound;
        }

        if (found.Iep.Objectives.SingleOrDefault(o => o.Id == objectiveId) is not { } objective)
        {
            return IepErrors.ObjectiveNotFound;
        }

        if (!rights.MayEdit(objective))
        {
            return IepErrors.ObjectiveNotYours;
        }

        Result<IepToChange> open = Open(found, expectedVersion, null);
        return open.IsFailure ? open.Error : objective.IsReadOnly ? IepErrors.ObjectiveReadOnly : new ObjectiveToChange(found with { Objective = objective }, objective);
    }

    /// <summary>Saves an edit that changed something. Without changes there is nothing to save or to tell.</summary>
    public async Task<IepItem> SaveAsync(
        IepToChange found, IepHistoryKind kind, Func<IndividualPlan, DateTimeOffset, IReadOnlyList<IepChange>> edit, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyList<IepChange> changes = edit(found.Iep, now);
        return changes.Count > 0 ? await SaveAsync(found, kind, changes, now, ct) : await ItemAsync(found, ct);
    }

    /// <summary>The same with an event for whom it concerns beside the care team.</summary>
    /// <param name="also">Made with the moment of the edit.</param>
    public async Task<IepItem> SaveAsync(
        IepToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Func<DateTimeOffset, IIntegrationEvent> also, CancellationToken ct)
    {
        if (changes.Count == 0)
        {
            return await ItemAsync(found, ct);
        }

        DateTimeOffset now = clock.GetUtcNow();
        Tell(also(now));
        return await SaveAsync(found, kind, found.Iep.Changed(changes, now), now, ct);
    }

    /// <summary>Saves an edit, with its line in the history and its event, one for each optional section that it changed, and one for what the
    /// guardians see of it.</summary>
    public async Task<IepItem> SaveAsync(IepToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, DateTimeOffset now, CancellationToken ct)
    {
        history.Record(found.Iep, kind, changes, UserId, now);
        IReadOnlyList<IepSection> sections = found.Iep.TakeChangedSections();
        foreach (IepSection section in sections)
        {
            Tell(new IepSectionChanged(Guid.CreateVersion7(), now, found.Iep.Id, found.Iep.StudentId, section.ToString(), UserId));
        }

        if (GuardianPart.ChangedBy(found, kind, changes, sections) is { Count: > 0 } news)
        {
            Tell(new IepVisiblePartsChanged(Guid.CreateVersion7(), now, found.Iep.Id, found.Iep.StudentId, news, UserId));
        }

        await db.SaveChangesAsync(ct);
        return await ItemAsync(found, ct);
    }

    public Task<IepItem> ItemAsync(IepToChange found, CancellationToken ct) => ieps.ItemAsync(found.Iep.Id, found.Rights, ct);

    /// <summary>A reader who may not is told so; for everyone else there is no such IEP.</summary>
    /// <param name="refusal">What a reader is told; null for the refusal of what only a Supervisor does.</param>
    private static Error? RefusalOf(StudentIepRights rights, bool may, Error? refusal = null) =>
        may ? null : rights.Right == IepRight.None ? IepErrors.IepNotFound : refusal ?? IepErrors.IepSupervisorOnly;

    /// <param name="refusal">What a reader is told who may not; null for the refusal of what only a Supervisor does.</param>
    private async Task<Result<IepToChange>> FindForAsync(
        Guid id, uint? expectedVersion, Func<StudentIepRights, bool> may, Error? refusal, CancellationToken ct, Error? unlessDraft = null)
    {
        StudentIepRights rights = await access.ToIepAsync(id, ct);
        return RefusalOf(rights, may(rights), refusal) is { } refused ? refused
            : await LoadAsync(id, rights, ct) is { } found ? Open(found, expectedVersion, unlessDraft) : IepErrors.IepNotFound;
    }

    /// <returns>Null when it was deleted while the caller waited for the lock.</returns>
    private async Task<IepToChange?> LoadAsync(Guid id, StudentIepRights rights, CancellationToken ct)
    {
        await db.Database.LockAsync(IepLocks.Student, rights.Student!.Id, ct);
        return await db.Ieps.Include(i => i.Objectives).WithParts().SingleOrDefaultAsync(i => i.Id == id, ct) is { } iep
            ? new IepToChange(iep, await access.AfterLockAsync(rights, ct))
            : null;
    }

    /// <summary>An IEP that ended gives the same refusal to every change.</summary>
    private static Result<IepToChange> Open(IepToChange found, uint? expectedVersion, Error? unlessDraft) =>
        !found.Iep.IsOpen ? IepErrors.IepNotOpen
            : unlessDraft is not null && found.Iep.Status != IepStatus.Draft ? unlessDraft
            : InVersion(found, expectedVersion);

    private static Result<IepToChange> InVersion(IepToChange found, uint? expectedVersion) =>
        expectedVersion is { } expected && expected != found.Iep.Version ? ConcurrencyErrors.Conflict : found;
}
