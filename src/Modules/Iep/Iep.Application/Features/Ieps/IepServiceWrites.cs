using BuildingBlocks.Events;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>A part of an IEP that the caller may change.</summary>
internal sealed record PartToChange<TPart>(IepToChange Edit, TPart Part);

/// <summary>What the edits of the session services and the support services share.</summary>
internal sealed class IepServiceWrites(IepDbContext db, IepEditWrites edits, ServiceOfferReads offer, IUserDirectory users, TimeProvider clock)
{
    public async Task<Result<PartToChange<SessionService>>> FindSessionServiceAsync(Guid iepId, Guid id, uint? expectedVersion, CancellationToken ct)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct);
        return found.IsFailure ? found.Error
            : await db.SessionServices.SingleOrDefaultAsync(s => s.Id == id && s.IepId == iepId, ct) is { } service
                ? new PartToChange<SessionService>(found.Value!, service)
                : IepErrors.ServiceNotFound;
    }

    /// <summary>Not one that was only suggested.</summary>
    public async Task<Result<PartToChange<SupportService>>> FindSupportServiceAsync(Guid iepId, Guid id, uint? expectedVersion, CancellationToken ct)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct);
        return found.IsFailure ? found.Error
            : await db.SupportServices.SingleOrDefaultAsync(s => s.Id == id && s.IepId == iepId && s.AddedAt != null, ct) is { } service
                ? new PartToChange<SupportService>(found.Value!, service)
                : IepErrors.ServiceNotFound;
    }

    /// <summary>The entry that a service gets. The one it has stays as it was picked; another one has to be offered now.</summary>
    /// <param name="current">Null for a new service.</param>
    public async Task<Result<PickedService>> EntryAsync(IepToChange edit, Guid id, PickedService? current, CancellationToken ct)
    {
        if (current?.Entry.Id == id)
        {
            return current;
        }

        if (current is not null && edit.Iep.Status != IepStatus.Draft)
        {
            return IepErrors.ServiceEntryOnDraftOnly;
        }

        return await offer.PickAsync(edit.Iep.StudentId, id, ct) is { } picked ? picked : IepErrors.ServiceNotOffered;
    }

    /// <summary>Saves an edit that changed something, with its event for other modules.</summary>
    /// <param name="message">Made with the moment of the edit.</param>
    public async Task<IepItem> SaveAsync(
        IepToChange edit, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Func<DateTimeOffset, IIntegrationEvent> message, CancellationToken ct)
    {
        if (changes.Count == 0)
        {
            return await edits.ItemAsync(edit, ct);
        }

        DateTimeOffset now = clock.GetUtcNow();
        edit.Iep.PartChanged(now);
        db.Outbox().Enqueue(message(now));
        return await edits.SaveAsync(edit, kind, changes, now, ct);
    }

    /// <summary>People as the history shows them.</summary>
    public async Task<IReadOnlyDictionary<Guid, IepValue>> ShownAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids, ct)).ToDictionary(u => u.Id, u => new IepValue(null, u.FullName, u.FullNameEn ?? u.FullName));

    public async Task<IepValue> ShownAsync(Guid id, CancellationToken ct) => (await ShownAsync([id], ct))[id];
}

internal static class ServiceDates
{
    public static readonly ValidationError EndsBeforeItStarts =
        new([new FieldError("endDate", ValidationErrorCodes.Range, "The end date is not before the start date.")]);

    /// <summary>A date that is left out is that of the IEP.</summary>
    public static void EndDateIsNotBeforeStart<T>(this AbstractValidator<T> validator, Func<T, DateOnly?> start, Func<T, DateOnly?> end) =>
        validator.RuleFor(c => c).Must(c => !(end(c) < start(c))).OverridePropertyName("EndDate").WithErrorCode(ValidationErrorCodes.Range);
}
