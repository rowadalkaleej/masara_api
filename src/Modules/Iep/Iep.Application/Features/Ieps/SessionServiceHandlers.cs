using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using FluentValidation;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>The limits are those of a service in the catalog.</summary>
internal abstract class SessionServiceValidator<T> : AbstractValidator<T>
    where T : ISessionServiceValues
{
    protected SessionServiceValidator()
    {
        RuleFor(c => c.ServiceId).NotNull();
        RuleFor(c => c.SessionsPerWeek).InclusiveBetween(1, CatalogDefinitions.MaxSessionsPerWeek);
        RuleFor(c => c.SessionMinutes).InclusiveBetween(CatalogDefinitions.MinSessionMinutes, CatalogDefinitions.MaxSessionMinutes);
        RuleFor(c => c.Mode).Must(m => m is null or nameof(ServiceMode.Individual) or nameof(ServiceMode.Group)).WithErrorCode(ValidationErrorCodes.Invalid);
        this.EndDateIsNotBeforeStart(c => c.StartDate, c => c.EndDate);
    }
}

internal static class SessionServiceValues
{
    /// <summary>What the service becomes, with the defaults of the entry for what is left out. What the entry says about individual
    /// or group is kept to; when it allows both, somebody has to say which.</summary>
    public static Result<SessionServiceTerms> TermsOf(ISessionServiceValues values, PickedService service)
    {
        int? sessionsPerWeek = values.SessionsPerWeek ?? service.SessionsPerWeek;
        int? sessionMinutes = values.SessionMinutes ?? service.SessionMinutes;
        string? mode = values.Mode ?? (service.Mode == ServiceMode.Both ? null : service.Mode.ToString());
        string[] missing =
        [
            .. sessionsPerWeek is null ? ["sessionsPerWeek"] : Array.Empty<string>(),
            .. sessionMinutes is null ? ["sessionMinutes"] : Array.Empty<string>(),
            .. mode is null ? ["mode"] : Array.Empty<string>(),
        ];
        if (missing.Length > 0)
        {
            return new ValidationError([.. missing.Select(f => new FieldError(f, ValidationErrorCodes.Required, "The catalog has no default for it."))]);
        }

        return service.Mode == ServiceMode.Both || mode == service.Mode.ToString()
            ? new SessionServiceTerms(
                service.Entry, service.Mode, sessionsPerWeek!.Value, sessionMinutes!.Value, mode == nameof(ServiceMode.Group), values.StartDate, values.EndDate)
            : IepErrors.ServiceModeNotOffered;
    }
}

internal sealed class AddSessionServiceValidator : SessionServiceValidator<AddSessionServiceCommand>
{
    public AddSessionServiceValidator() => RuleFor(c => c.ProviderId).NotNull();
}

internal sealed class AddSessionServiceHandler(IepDbContext db, IepEditWrites edits, IepServiceWrites services, CareTeamReads careTeams, IepReads ieps, TimeProvider clock)
    : ICommandHandler<AddSessionServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddSessionServiceCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IepToChange edit = found.Value!;
        Result<PickedService> entry = await services.EntryAsync(edit, command.ServiceId!.Value, null, ct);
        Result<SessionServiceTerms> terms = entry.IsFailure ? entry.Error : SessionServiceValues.TermsOf(command, entry.Value!);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        Guid provider = command.ProviderId!.Value;
        if (!(await careTeams.WithAccessAsync(edit.Rights.Student!, ct)).Contains(provider))
        {
            return IepErrors.ProviderNotOnCareTeam;
        }

        (SessionService service, IReadOnlyList<IepChange> changes) = SessionService.Add(
            edit.Iep.Id, terms.Value!, provider, await ieps.NameAsync(provider, ct), edits.UserId, clock.GetUtcNow());
        db.SessionServices.Add(service);
        return await services.SaveAsync(
            new PartToChange<SessionService>(edit, service), IepHistoryKind.SessionServiceAdded, changes, null,
            now => new IepServiceAdded(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct);
    }
}

internal sealed class ChangeSessionServiceValidator : SessionServiceValidator<ChangeSessionServiceCommand>
{
    /// <summary>The defaults of the entry are for a new service.</summary>
    public ChangeSessionServiceValidator()
    {
        RuleFor(c => c.SessionsPerWeek).NotNull();
        RuleFor(c => c.SessionMinutes).NotNull();
    }
}

internal sealed class ChangeSessionServiceHandler(IepEditWrites edits, IepServiceWrites services, IepReads ieps)
    : ICommandHandler<ChangeSessionServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeSessionServiceCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(command.Id, command.SessionServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        Result<PickedService> entry = await services.EntryAsync(edit, command.ServiceId!.Value, new PickedService(service.Entry, service.EntryMode), ct);
        Result<SessionServiceTerms> terms = entry.IsFailure ? entry.Error : SessionServiceValues.TermsOf(command, entry.Value!);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        IReadOnlyList<IepChange> changes = service.Change(terms.Value!, await ieps.NameAsync(service.ProviderId, ct));
        return await services.SaveAsync(
            found.Value, IepHistoryKind.SessionServiceChanged, changes, command.ConfirmedDays,
            now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct);
    }
}

internal sealed class SetTotalSessionsValidator : AbstractValidator<SetTotalSessionsCommand>
{
    public SetTotalSessionsValidator() => RuleFor(c => c.TotalSessions).InclusiveBetween(1, SessionService.MaxTotal);
}

internal sealed class SetTotalSessionsHandler(IepEditWrites edits, IepServiceWrites services, IepReads ieps)
    : ICommandHandler<SetTotalSessionsCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(SetTotalSessionsCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(command.Id, command.SessionServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        IReadOnlyList<IepChange> changes = service.SetTotal(command.TotalSessions, await ieps.NameAsync(service.ProviderId, ct));
        return await services.SaveAsync(
            found.Value, IepHistoryKind.SessionServiceChanged, changes, command.ConfirmedDays,
            now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct,
            SessionNumber.Set);
    }
}

internal sealed class EndSessionServiceValidator : AbstractValidator<EndSessionServiceCommand>
{
    public EndSessionServiceValidator() => RuleFor(c => c.EndDate).NotNull();
}

internal sealed class EndSessionServiceHandler(IepEditWrites edits, IepServiceWrites services, IepReads ieps)
    : ICommandHandler<EndSessionServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(EndSessionServiceCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(command.Id, command.SessionServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        DateOnly end = command.EndDate!.Value;
        if (end < service.StartDate)
        {
            return ServiceDates.EndsBeforeItStarts;
        }

        IReadOnlyList<IepChange> changes = service.End(end, await ieps.NameAsync(service.ProviderId, ct));
        return await services.SaveAsync(
            found.Value, IepHistoryKind.SessionServiceEnded, changes, command.ConfirmedDays,
            now => new IepServiceEnded(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, end, edits.UserId), ct);
    }
}

/// <summary>No event for other modules: they work with the services of an Active IEP, and <see cref="IepActivated"/> names those.</summary>
internal sealed class RemoveSessionServiceHandler(IepDbContext db, IepEditWrites edits, IepServiceWrites services, IepReads ieps)
    : ICommandHandler<RemoveSessionServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveSessionServiceCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(
            command.Id, command.SessionServiceId, command.ExpectedVersion, ct, IepErrors.ServiceRemovedOnDraftOnly);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        IReadOnlyList<IepChange> removal = service.Removal(await ieps.NameAsync(service.ProviderId, ct));
        db.SessionServices.Remove(service);
        return await edits.SaveAsync(edit, IepHistoryKind.SessionServiceRemoved, (i, now) => i.Changed(removal, now), ct);
    }
}

internal sealed class ChangeServiceProviderValidator : AbstractValidator<ChangeServiceProviderCommand>
{
    public ChangeServiceProviderValidator()
    {
        RuleFor(c => c.ProviderId).NotNull();
        RuleFor(c => c.TakenOver).Must(t => t is null || t.All(o => o is not null) && t.DistinctBy(o => o.ObjectiveId).Count() == t.Count)
            .WithErrorCode(ValidationErrorCodes.Invalid);
    }
}

internal sealed class ChangeServiceProviderHandler(
    IepEditWrites edits, IepServiceWrites services, SessionWrites sessions, OpenSessionWrites openSessions, ClassScheduleWrites schedules,
    HolderChangeWrites holders, BranchDateReads dates, IepReads ieps, CareTeamReads careTeams, TimeProvider clock)
    : ICommandHandler<ChangeServiceProviderCommand, ServiceProviderChange>
{
    public async Task<Result<ServiceProviderChange>> HandleAsync(ChangeServiceProviderCommand command, CancellationToken ct = default)
    {
        // Its sessions come to the days of somebody else, so the lock of the branch comes first, as for every plan of a day.
        Guid? branchId = await schedules.LockBranchOfAsync(command.Id, ct);
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(command.Id, command.SessionServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        if (edit.Rights.Student!.BranchId != branchId)
        {
            return ConcurrencyErrors.Conflict;
        }

        (Guid previous, Guid next) = (service.ProviderId, command.ProviderId!.Value);
        IReadOnlyList<ObjectiveTakenOver> takenOver = command.TakenOver ?? [];
        if (await RefusalAsync(edit, service, next, takenOver, ct) is { } refused)
        {
            return refused;
        }

        (IepObjective Objective, Guid Taker)[] handedOver =
            [.. takenOver.Select(t => (edit.Iep.Objectives.Single(o => o.Id == t.ObjectiveId), t.ResponsibleId))];
        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync(
            [previous, next, .. handedOver.Select(h => h.Taker), .. handedOver.Select(h => h.Objective.ResponsibleId).OfType<Guid>()], ct);
        List<IepChange> changes = next == previous ? [] : [service.GiveTo(next, names[previous], names[next])];
        foreach ((IepObjective objective, Guid taker) in handedOver)
        {
            changes.AddRange(objective.GiveTo(taker, objective.ResponsibleId is { } before ? names[before] : null, names[taker]));
        }

        if (next != previous)
        {
            await openSessions.LeaveRoomsElsewhereAsync(edit.Rights.Student, ct);
            IReadOnlyList<(Session Session, Guid HolderId)> held = await holders.HoldersAsync(edit.Rights.Student, service.Id, ct);
            Result<IReadOnlyList<IepChange>> followed = await sessions.FollowAsync(edit, [service], null, ct);
            if (followed.IsFailure)
            {
                return followed.Error;
            }

            await holders.FollowAsync(edit.Rights.Student, service, held, ct);
            changes.AddRange(followed.Value!);
        }

        IepItem iep = await SaveAsync(edit, service, previous, changes, ct);
        return next == previous
            ? new ServiceProviderChange(iep, null, [])
            : new ServiceProviderChange(iep, (await ieps.PeopleAsync([previous], ct))[previous],
            [
                .. edit.Iep.Objectives.Where(o => o.ResponsibleId == previous && !o.IsReadOnly).OrderBy(o => o.PerformanceEn, StringComparer.Ordinal)
                    .Select(o => new IepObjectiveName(o.Id, new IepText(o.PerformanceAr, o.PerformanceEn))),
            ]);
    }

    /// <summary>An objective is taken over by the rules of <see cref="ChangeResponsibleHandler"/>.</summary>
    private async Task<Error?> RefusalAsync(
        IepToChange edit, SessionService service, Guid next, IReadOnlyList<ObjectiveTakenOver> takenOver, CancellationToken ct)
    {
        IReadOnlySet<Guid> members = await careTeams.WithAccessAsync(edit.Rights.Student!, ct);
        IepObjective?[] objectives = [.. takenOver.Select(t => edit.Iep.Objectives.SingleOrDefault(o => o.Id == t.ObjectiveId))];
        bool isAnother = next != service.ProviderId;
        return isAnother && service.HasEnded(await dates.TodayAsync(edit.Rights.Student!, ct)) ? IepErrors.ServiceEnded
            : isAnother && !members.Contains(next) ? IepErrors.ProviderNotOnCareTeam
            : objectives.Contains(null) ? IepErrors.ObjectiveNotFound
            : objectives.Any(o => o!.IsReadOnly) ? IepErrors.ObjectiveReadOnly
            : takenOver.Any(t => !members.Contains(t.ResponsibleId)) ? IepErrors.ResponsibleWithoutAccess
            : null;
    }

    /// <summary>One edit with one line in the history, also when objectives go along with the service.</summary>
    private async Task<IepItem> SaveAsync(IepToChange edit, SessionService service, Guid previous, List<IepChange> changes, CancellationToken ct)
    {
        if (changes.Count == 0)
        {
            return await edits.ItemAsync(edit, ct);
        }

        DateTimeOffset now = clock.GetUtcNow();
        bool isAnother = service.ProviderId != previous;
        if (isAnother)
        {
            edits.Tell(new IepServiceProviderChanged(
                Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, previous, service.ProviderId, edits.UserId));
        }

        return await edits.SaveAsync(
            edit, isAnother ? IepHistoryKind.ServiceProviderChanged : IepHistoryKind.ResponsibleChanged, edit.Iep.Changed(changes, now), now, ct);
    }
}
