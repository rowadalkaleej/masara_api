using BuildingBlocks.Messaging;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal abstract class SupportServiceValidator<T> : AbstractValidator<T>
    where T : ISupportServiceValues
{
    protected SupportServiceValidator()
    {
        RuleFor(c => c.ServiceId).NotNull();
        RuleFor(c => c.Goal).NotEmpty().MaximumLength(Written.NoteMaxLength);
        RuleFor(c => c.Activities).NotEmpty().MaximumLength(Written.NoteMaxLength);
        RuleFor(c => c.ResponsibleId).NotNull();
        RuleFor(c => c.OutsideCentre).MaximumLength(SupportService.CentreMaxLength);
        this.EndDateIsNotBeforeStart(c => c.StartDate, c => c.EndDate);
    }
}

/// <summary>What the support services do, whether a Supervisor adds one or approves a suggested one.</summary>
internal sealed class SupportServiceWrites(IepDbContext db, IepServiceWrites services, IepReads ieps, IUserDirectory users)
{
    /// <summary>What the service becomes. The responsible person is checked when they are chosen, and may leave the branch
    /// later.</summary>
    /// <param name="current">Null for a new service.</param>
    public async Task<Result<SupportServiceTerms>> TermsAsync(IepToChange edit, ISupportServiceValues values, SupportService? current, CancellationToken ct)
    {
        Result<PickedService> entry = await services.EntryAsync(
            edit, values.ServiceId!.Value, current is null ? null : new PickedService(current.Entry, ServiceMode.Both), ct);
        if (entry.IsFailure)
        {
            return entry.Error;
        }

        Guid responsible = values.ResponsibleId!.Value;
        return responsible == current?.ResponsibleId
            || (await users.FilterStaffOfBranchAsync(edit.Rights.Student!.BranchId, [responsible], ct)).Contains(responsible)
            ? new SupportServiceTerms(
                entry.Value!.Entry, values.Goal!.Trim(), values.Activities!.Trim(), values.StartDate, values.EndDate, responsible,
                Written.OrNull(values.OutsideCentre))
            : IepErrors.ResponsibleNotStaff;
    }

    /// <summary>Makes a new one, or the one that was suggested, part of the IEP.</summary>
    public async Task<IepItem> AddAsync(IepToChange edit, SupportService service, Guid by, DateTimeOffset at, CancellationToken ct)
    {
        IReadOnlyList<IepChange> changes = service.Add(await ieps.NameAsync(service.ResponsibleId, ct), by, at);
        return await services.SaveAsync(
            edit, IepHistoryKind.SupportServiceAdded, changes,
            now => new IepServiceAdded(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: false, by), ct);
    }

    public async Task<IepItem> AddSuggestedAsync(IepToChange edit, Guid suggestionId, Guid by, DateTimeOffset at, CancellationToken ct) =>
        await AddAsync(edit, await db.SupportServices.SingleAsync(s => s.SuggestionId == suggestionId, ct), by, at, ct);
}

internal sealed class AddSupportServiceValidator : SupportServiceValidator<AddSupportServiceCommand>;

internal sealed class AddSupportServiceHandler(IepDbContext db, IepEditWrites edits, SupportServiceWrites support, TimeProvider clock)
    : ICommandHandler<AddSupportServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddSupportServiceCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        Result<SupportServiceTerms> terms = found.IsFailure ? found.Error : await support.TermsAsync(found.Value!, command, null, ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        var service = SupportService.Of(command.Id, terms.Value!, suggestionId: null);
        db.SupportServices.Add(service);
        return await support.AddAsync(found.Value!, service, edits.UserId, clock.GetUtcNow(), ct);
    }
}

internal sealed class ChangeSupportServiceValidator : SupportServiceValidator<ChangeSupportServiceCommand>;

internal sealed class ChangeSupportServiceHandler(IepEditWrites edits, IepServiceWrites services, SupportServiceWrites support, IepReads ieps)
    : ICommandHandler<ChangeSupportServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeSupportServiceCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SupportService>> found = await services.FindSupportServiceAsync(command.Id, command.SupportServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SupportService service) = found.Value!;
        Result<SupportServiceTerms> terms = await support.TermsAsync(edit, command, service, ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync([service.ResponsibleId, terms.Value!.ResponsibleId], ct);
        IReadOnlyList<IepChange> changes = service.Change(terms.Value, names[service.ResponsibleId], names[terms.Value.ResponsibleId]);
        return await services.SaveAsync(
            edit, IepHistoryKind.SupportServiceChanged, changes,
            now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: false, edits.UserId), ct);
    }
}

internal sealed class EndSupportServiceValidator : AbstractValidator<EndSupportServiceCommand>
{
    public EndSupportServiceValidator() => RuleFor(c => c.EndDate).NotNull();
}

internal sealed class EndSupportServiceHandler(IepEditWrites edits, IepServiceWrites services) : ICommandHandler<EndSupportServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(EndSupportServiceCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SupportService>> found = await services.FindSupportServiceAsync(command.Id, command.SupportServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SupportService service) = found.Value!;
        DateOnly end = command.EndDate!.Value;
        if (end < service.StartDate)
        {
            return ServiceDates.EndsBeforeItStarts;
        }

        return await services.SaveAsync(
            edit, IepHistoryKind.SupportServiceEnded, service.End(end),
            now => new IepServiceEnded(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: false, end, edits.UserId), ct);
    }
}

/// <summary>Also one that came of a suggestion. The suggestion stays decided, as that of an accommodation that is removed.</summary>
internal sealed class RemoveSupportServiceHandler(IepDbContext db, IepEditWrites edits, IepServiceWrites services, IepReads ieps)
    : ICommandHandler<RemoveSupportServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveSupportServiceCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SupportService>> found = await services.FindSupportServiceAsync(
            command.Id, command.SupportServiceId, command.ExpectedVersion, ct, IepErrors.ServiceRemovedOnDraftOnly);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SupportService service) = found.Value!;
        IReadOnlyList<IepChange> removal = service.Removal(await ieps.NameAsync(service.ResponsibleId, ct));
        db.SupportServices.Remove(service);
        return await edits.SaveAsync(edit, IepHistoryKind.SupportServiceRemoved, (i, now) => i.Changed(removal, now), ct);
    }
}

internal sealed class SuggestSupportServiceValidator : SupportServiceValidator<SuggestSupportServiceCommand>;

internal sealed class SuggestSupportServiceHandler(IepDbContext db, IepEditWrites edits, SuggestionWrites suggestions, SupportServiceWrites support)
    : ICommandHandler<SuggestSupportServiceCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(SuggestSupportServiceCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindToSuggestAsync(command.Id, command.ExpectedVersion, ct);
        Result<SupportServiceTerms> terms = found.IsFailure ? found.Error : await support.TermsAsync(found.Value!, command, null, ct);
        return terms.IsFailure
            ? terms.Error
            : await suggestions.SuggestAsync(
                found.Value!, SuggestionKind.SupportService, suggestion => db.SupportServices.Add(SupportService.Of(command.Id, terms.Value!, suggestion)), ct);
    }
}
