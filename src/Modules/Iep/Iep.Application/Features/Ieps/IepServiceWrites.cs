using BuildingBlocks.Events;
using BuildingBlocks.Validation;
using FluentValidation;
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
internal sealed class IepServiceWrites(IepDbContext db, IepEditWrites edits, ServiceOfferReads offer, SessionWrites sessions)
{
    /// <param name="unlessDraft">The refusal when only a Draft may change so; null when an Active IEP may too.</param>
    public async Task<Result<PartToChange<SessionService>>> FindSessionServiceAsync(
        Guid iepId, Guid id, uint? expectedVersion, CancellationToken ct, Error? unlessDraft = null)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct, unlessDraft);
        return found.IsFailure ? found.Error
            : await db.SessionServices.SingleOrDefaultAsync(s => s.Id == id && s.IepId == iepId, ct) is { } service
                ? new PartToChange<SessionService>(found.Value!, service)
                : IepErrors.ServiceNotFound;
    }

    /// <summary>Not one that was only suggested.</summary>
    /// <param name="unlessDraft">As for a session service.</param>
    public async Task<Result<PartToChange<SupportService>>> FindSupportServiceAsync(
        Guid iepId, Guid id, uint? expectedVersion, CancellationToken ct, Error? unlessDraft = null)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct, unlessDraft);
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

    /// <summary>The same for a session service, whose sessions follow the edit (<see cref="SessionWrites"/>).</summary>
    /// <param name="confirmedDays">Of the sessions that may go; null when the edit never makes fewer.</param>
    public async Task<Result<IepItem>> SaveAsync(
        PartToChange<SessionService> found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, IReadOnlyList<DateOnly>? confirmedDays,
        Func<DateTimeOffset, IIntegrationEvent> message, CancellationToken ct, SessionNumber number = SessionNumber.Follows)
    {
        if (changes.Count == 0)
        {
            return await edits.ItemAsync(found.Edit, ct);
        }

        Result<IReadOnlyList<IepChange>> followed = await sessions.FollowAsync(found.Edit, [found.Part], confirmedDays, ct, number);
        return followed.IsFailure ? followed.Error : await edits.SaveAsync(found.Edit, kind, [.. changes, .. followed.Value!], message, ct);
    }

    /// <summary>Saves an edit that changed something, with its event for other modules.</summary>
    /// <param name="message">Made with the moment of the edit.</param>
    public Task<IepItem> SaveAsync(
        IepToChange edit, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Func<DateTimeOffset, IIntegrationEvent> message, CancellationToken ct) =>
        edits.SaveAsync(edit, kind, changes, message, ct);
}

internal static class ServiceDates
{
    public static readonly ValidationError EndsBeforeItStarts =
        new([new FieldError("endDate", ValidationErrorCodes.Range, "The end date is not before the start date.")]);

    /// <summary>A date that is left out is that of the IEP.</summary>
    public static void EndDateIsNotBeforeStart<T>(this AbstractValidator<T> validator, Func<T, DateOnly?> start, Func<T, DateOnly?> end) =>
        validator.RuleFor(c => c).Must(c => !(end(c) < start(c))).OverridePropertyName("EndDate").WithErrorCode(ValidationErrorCodes.Range);
}
