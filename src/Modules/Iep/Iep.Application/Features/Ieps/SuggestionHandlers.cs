using System.Diagnostics;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>Suggesting a part for an IEP and deciding on it, the same for every <see cref="SuggestionKind"/>. A suggestion is no edit
/// of the IEP, so it has no line in the history and the care team is not told. Approving it is one.</summary>
internal sealed class SuggestionWrites(IepDbContext db, IepEditWrites edits, TimeProvider clock)
{
    /// <param name="addPart">Adds the row of what is suggested, with the id of the suggestion.</param>
    public async Task<IepItem> SuggestAsync(IepToChange found, SuggestionKind kind, Action<Guid> addPart, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var suggestion = IepSuggestion.Of(found.Iep.Id, kind, edits.UserId, now);
        db.Suggestions.Add(suggestion);
        addPart(suggestion.Id);
        edits.Tell(new IepSuggestionMade(Guid.CreateVersion7(), now, found.Iep.Id, found.Iep.StudentId, suggestion.Id, edits.UserId));
        return await SaveAsync(found, now, ct);
    }

    /// <summary>A suggestion that still waits, for a Supervisor.</summary>
    public async Task<Result<PartToChange<IepSuggestion>>> FindWaitingAsync(Guid iepId, Guid id, uint? expectedVersion, CancellationToken ct)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct);
        return found.IsFailure ? found.Error
            : await db.Suggestions.SingleOrDefaultAsync(s => s.Id == id && s.IepId == iepId, ct) is not { } suggestion ? IepErrors.SuggestionNotFound
            : suggestion.Status != SuggestionStatus.Waiting ? IepErrors.SuggestionDecided
            : new PartToChange<IepSuggestion>(found.Value!, suggestion);
    }

    public async Task<IepItem> RejectAsync(PartToChange<IepSuggestion> found, string? reason, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        found.Part.Reject(reason, edits.UserId, now);
        IndividualPlan iep = found.Edit.Iep;
        edits.Tell(new IepSuggestionRejected(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, found.Part.Id, edits.UserId));
        return await SaveAsync(found.Edit, now, ct);
    }

    private async Task<IepItem> SaveAsync(IepToChange found, DateTimeOffset now, CancellationToken ct)
    {
        found.Iep.PartChanged(now);
        await db.SaveChangesAsync(ct);
        return await edits.ItemAsync(found, ct);
    }
}

internal sealed class ApproveSuggestionHandler(
    IepEditWrites edits, SuggestionWrites suggestions, SupportServiceWrites support, AccommodationWrites accommodations, TimeProvider clock)
    : ICommandHandler<ApproveSuggestionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ApproveSuggestionCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<IepSuggestion>> found = await suggestions.FindWaitingAsync(command.Id, command.SuggestionId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, IepSuggestion suggestion) = found.Value!;
        DateTimeOffset now = clock.GetUtcNow();
        suggestion.Approve(edits.UserId, now);
        return suggestion.Kind switch
        {
            SuggestionKind.SupportService => await support.AddSuggestedAsync(edit, suggestion.Id, edits.UserId, now, ct),
            SuggestionKind.Accommodation => await accommodations.AddSuggestedAsync(edit, suggestion.Id, ct),
            _ => throw new UnreachableException(),
        };
    }
}

internal sealed class RejectSuggestionValidator : AbstractValidator<RejectSuggestionCommand>
{
    public RejectSuggestionValidator() => RuleFor(c => c.Reason).MaximumLength(Written.NoteMaxLength);
}

internal sealed class RejectSuggestionHandler(SuggestionWrites suggestions) : ICommandHandler<RejectSuggestionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RejectSuggestionCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<IepSuggestion>> found = await suggestions.FindWaitingAsync(command.Id, command.SuggestionId, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error : await suggestions.RejectAsync(found.Value!, Written.OrNull(command.Reason), ct);
    }
}

/// <summary>Tells the Supervisors of the student's branch that a suggestion waits, of whatever kind. Not when somebody decided on it by
/// now.</summary>
internal sealed class SuggestionWaitingNotification(IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<IepSuggestionMade>
{
    public async Task HandleAsync(IepSuggestionMade e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if ((await work.WaitingSuggestionsAsync(e.IepId, ct)).Contains(e.SuggestionId))
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepSuggestionWaiting, e.By, ct, subjectId: e.SuggestionId);
        }
    }
}

/// <summary>An approved one is handled with the edit that it is.</summary>
internal sealed class SuggestionRejectedHandler(IepWorkWrites work) : IIntegrationEventHandler<IepSuggestionRejected>
{
    public async Task HandleAsync(IepSuggestionRejected e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkSuggestionsAsync(e.IepId, ct);
    }
}
