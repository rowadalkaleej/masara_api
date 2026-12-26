using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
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

internal sealed class AddSessionServiceHandler(IepDbContext db, IepEditWrites edits, IepServiceWrites services, CareTeamReads careTeam, TimeProvider clock)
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
        if (!(await careTeam.WithAccessAsync(edit.Rights.Student!, ct)).Contains(provider))
        {
            return IepErrors.ProviderNotOnCareTeam;
        }

        (SessionService service, IReadOnlyList<IepChange> changes) = SessionService.Add(
            edit.Iep.Id, terms.Value!, provider, await services.ShownAsync(provider, ct), edits.UserId, clock.GetUtcNow());
        db.SessionServices.Add(service);
        return await services.SaveAsync(
            edit, IepHistoryKind.SessionServiceAdded, changes,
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

internal sealed class ChangeSessionServiceHandler(IepEditWrites edits, IepServiceWrites services) : ICommandHandler<ChangeSessionServiceCommand, IepItem>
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

        IReadOnlyList<IepChange> changes = service.Change(terms.Value!, await services.ShownAsync(service.ProviderId, ct));
        return await services.SaveAsync(
            edit, IepHistoryKind.SessionServiceChanged, changes,
            now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct);
    }
}

internal sealed class SetTotalSessionsValidator : AbstractValidator<SetTotalSessionsCommand>
{
    /// <summary>A sanity limit: the most sessions per week for nearly four years.</summary>
    private const int MaxTotal = 10_000;

    public SetTotalSessionsValidator() => RuleFor(c => c.TotalSessions).InclusiveBetween(1, MaxTotal);
}

internal sealed class SetTotalSessionsHandler(IepEditWrites edits, IepServiceWrites services) : ICommandHandler<SetTotalSessionsCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(SetTotalSessionsCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(command.Id, command.SessionServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        IReadOnlyList<IepChange> changes = service.SetTotal(command.TotalSessions, await services.ShownAsync(service.ProviderId, ct));
        return await services.SaveAsync(
            edit, IepHistoryKind.SessionServiceChanged, changes,
            now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct);
    }
}

internal sealed class EndSessionServiceValidator : AbstractValidator<EndSessionServiceCommand>
{
    public EndSessionServiceValidator() => RuleFor(c => c.EndDate).NotNull();
}

internal sealed class EndSessionServiceHandler(IepEditWrites edits, IepServiceWrites services) : ICommandHandler<EndSessionServiceCommand, IepItem>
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

        IReadOnlyList<IepChange> changes = service.End(end, await services.ShownAsync(service.ProviderId, ct));
        return await services.SaveAsync(
            edit, IepHistoryKind.SessionServiceEnded, changes,
            now => new IepServiceEnded(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, end, edits.UserId), ct);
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
    IepDbContext db, IepEditWrites edits, IepServiceWrites services, IepServiceReads reads, CareTeamReads careTeam, TimeProvider clock)
    : ICommandHandler<ChangeServiceProviderCommand, ServiceProviderChange>
{
    public async Task<Result<ServiceProviderChange>> HandleAsync(ChangeServiceProviderCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(command.Id, command.SessionServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        (Guid previous, Guid next) = (service.ProviderId, command.ProviderId!.Value);
        IReadOnlyList<ObjectiveTakenOver> takenOver = command.TakenOver ?? [];
        if (await RefusalAsync(edit, service, next, takenOver, ct) is { } refused)
        {
            return refused;
        }

        var objectives = edit.Iep.Objectives.ToDictionary(o => o.Id);
        IReadOnlyDictionary<Guid, IepValue> people = await services.ShownAsync(
            [previous, next, .. takenOver.Select(t => t.ResponsibleId), .. takenOver.Select(t => objectives[t.ObjectiveId].ResponsibleId).OfType<Guid>()], ct);
        List<IepChange> changes = next == previous ? [] : [service.GiveTo(next, people[previous], people[next])];
        foreach ((IepObjective objective, Guid taker) in takenOver.Select(t => (objectives[t.ObjectiveId], t.ResponsibleId)).Where(t => t.Item1.ResponsibleId != t.ResponsibleId))
        {
            changes.Add(new IepChange(
                "responsible", objective.ResponsibleId is { } before ? people[before] : null, people[taker],
                IepValue.Of(new BilingualText(objective.PerformanceAr, objective.PerformanceEn))));
            objective.GiveTo(taker);
        }

        IepItem iep = await SaveAsync(edit, service, previous, changes, ct);
        return new ServiceProviderChange(
            iep, next == previous ? null : new IepPerson(previous, people[previous].Ar!, people[previous].En),
            next == previous ? [] :
            [
                .. edit.Iep.Objectives.Where(o => o.ResponsibleId == previous).OrderBy(o => o.PerformanceEn, StringComparer.Ordinal)
                    .Select(o => new IepObjectiveName(o.Id, new IepText(o.PerformanceAr, o.PerformanceEn))),
            ]);
    }

    private async Task<Error?> RefusalAsync(
        IepToChange edit, SessionService service, Guid next, IReadOnlyList<ObjectiveTakenOver> takenOver, CancellationToken ct)
    {
        IReadOnlySet<Guid> members = await careTeam.WithAccessAsync(edit.Rights.Student!, ct);
        bool isAnother = next != service.ProviderId;
        return isAnother && service.HasEnded(await reads.TodayAsync(edit.Rights.Student!, ct)) ? IepErrors.ServiceEnded
            : isAnother && !members.Contains(next) ? IepErrors.ProviderNotOnCareTeam
            : takenOver.Any(t => edit.Iep.Objectives.All(o => o.Id != t.ObjectiveId)) ? IepErrors.ObjectiveNotOnIep
            : takenOver.Any(t => !members.Contains(t.ResponsibleId)) ? IepErrors.TakerNotOnCareTeam
            : null;
    }

    private async Task<IepItem> SaveAsync(IepToChange edit, SessionService service, Guid previous, List<IepChange> changes, CancellationToken ct)
    {
        if (changes.Count == 0)
        {
            return await edits.ItemAsync(edit, ct);
        }

        DateTimeOffset now = clock.GetUtcNow();
        bool isAnother = service.ProviderId != previous;
        edit.Iep.PartChanged(now);
        if (isAnother)
        {
            db.Outbox().Enqueue(new IepServiceProviderChanged(
                Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, previous, service.ProviderId, edits.UserId));
        }

        if (changes.Count > (isAnother ? 1 : 0))
        {
            db.Outbox().Enqueue(new IepObjectivesHandedOver(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, edits.UserId));
        }

        return await edits.SaveAsync(edit, isAnother ? IepHistoryKind.ServiceProviderChanged : IepHistoryKind.ObjectivesHandedOver, changes, now, ct);
    }
}
