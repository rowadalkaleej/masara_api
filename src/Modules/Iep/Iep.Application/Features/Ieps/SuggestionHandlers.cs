using System.Diagnostics;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts.CareTeam;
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
    /// <summary>The IEP for who may suggest something for it.</summary>
    public Task<Result<IepToChange>> FindIepAsync(Guid iepId, uint? expectedVersion, CancellationToken ct) =>
        edits.FindAsync(iepId, expectedVersion, rights => rights.MaySuggest ? null : IepErrors.SuggestCareTeamOnly, ct);

    /// <param name="addPart">Adds the row of what is suggested, with the id of the suggestion.</param>
    public async Task<IepItem> SuggestAsync(IepToChange found, SuggestionKind kind, Action<Guid> addPart, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var suggestion = IepSuggestion.Of(found.Iep.Id, kind, edits.UserId, now);
        db.Suggestions.Add(suggestion);
        addPart(suggestion.Id);
        db.Outbox().Enqueue(new IepSuggestionMade(Guid.CreateVersion7(), now, found.Iep.Id, found.Iep.StudentId, suggestion.Id, edits.UserId));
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

    /// <summary>Marks it approved. Who calls it makes the part one of the IEP and saves.</summary>
    public void Approve(PartToChange<IepSuggestion> found, DateTimeOffset now)
    {
        found.Part.Approve(edits.UserId, now);
        Decided(found, now);
    }

    public async Task<IepItem> RejectAsync(PartToChange<IepSuggestion> found, string? reason, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        found.Part.Reject(reason, edits.UserId, now);
        Decided(found, now);
        return await SaveAsync(found.Edit, now, ct);
    }

    private void Decided(PartToChange<IepSuggestion> found, DateTimeOffset now) =>
        db.Outbox().Enqueue(new IepSuggestionDecided(
            Guid.CreateVersion7(), now, found.Edit.Iep.Id, found.Edit.Iep.StudentId, found.Part.Id, found.Part.Status == SuggestionStatus.Approved, edits.UserId));

    private async Task<IepItem> SaveAsync(IepToChange found, DateTimeOffset now, CancellationToken ct)
    {
        found.Iep.PartChanged(now);
        await db.SaveChangesAsync(ct);
        return await edits.ItemAsync(found, ct);
    }
}

internal sealed class ApproveSuggestionHandler(IepEditWrites edits, SuggestionWrites suggestions, SupportServiceWrites support, TimeProvider clock)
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
        suggestions.Approve(found.Value!, now);
        return suggestion.Kind switch
        {
            SuggestionKind.SupportService => await support.AddSuggestedAsync(edit, suggestion.Id, edits.UserId, now, ct),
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

/// <summary>Tells the Supervisors of the student's branch that a suggestion waits, of whatever kind. Not when somebody decided on it
/// before the message went out.</summary>
internal sealed class SuggestionWaitingNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<IepSuggestionMade>
{
    public async Task HandleAsync(IepSuggestionMade e, CancellationToken ct)
    {
        if (await db.Suggestions.AnyAsync(s => s.Id == e.SuggestionId && s.Status == SuggestionStatus.Waiting, ct))
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepSuggestionWaiting, e.By, ct, subjectId: e.SuggestionId);
        }
    }
}

internal sealed class SuggestionDecidedHandler(INotificationMarks marks) : IIntegrationEventHandler<IepSuggestionDecided>
{
    public Task HandleAsync(IepSuggestionDecided e, CancellationToken ct) =>
        marks.MarkHandledForEveryoneAsync([NotificationTemplateKeys.IepSuggestionWaiting], IepMessageWrites.LinkTo(e.IepId), [e.SuggestionId], ct);
}

/// <summary>The Supervisors who were asked to give the objectives of someone who left to somebody else are no longer waited for once
/// everyone responsible is on the care team.</summary>
internal sealed class ObjectivesHandedOverHandler(IepDbContext db, ICareTeamDirectory careTeams, INotificationMarks marks)
    : IIntegrationEventHandler<IepObjectivesHandedOver>
{
    public async Task HandleAsync(IepObjectivesHandedOver e, CancellationToken ct)
    {
        Guid[] members = [.. (await careTeams.GetMembersAsync([e.StudentId], ct)).Select(m => m.UserId)];
        if (!await db.Objectives.AnyAsync(o => o.IepId == e.IepId && o.ResponsibleId != null && !members.Contains(o.ResponsibleId.Value), ct))
        {
            await marks.MarkHandledForEveryoneAsync([NotificationTemplateKeys.IepObjectivesToReassign], IepMessageWrites.LinkTo(e.IepId), [e.IepId], ct);
        }
    }
}
