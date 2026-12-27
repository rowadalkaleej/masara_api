using BuildingBlocks;
using BuildingBlocks.Messaging;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Iep.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

/// <summary>What setting a done mark and taking one off share. Neither tells anybody, nor changes the status of the conversation. The handler
/// saves.</summary>
internal sealed class DoneMarkWrites(ConversationsDbContext db, ConversationAccess access, IFamilyActivities families, LiveWrites live)
{
    /// <summary>Before anything slow is done.</summary>
    public async Task<Result<(Conversation Conversation, ActivityRequest Request)>> FindAsync(
        Guid id, Func<ActivityRequest, bool> hasIt, Error missing, CancellationToken ct) =>
        await ForGuardianAsync(await access.FindToChangeAsync(id, ct), hasIt, missing, ct);

    /// <summary>The same, locked for the change, with everything as the last change left it.</summary>
    public async Task<Result<(Conversation Conversation, ActivityRequest Request)>> OpenAsync(
        Guid id, Func<ActivityRequest, bool> hasIt, Error missing, CancellationToken ct) =>
        await ForGuardianAsync(await access.OpenAsync(id, ct), hasIt, missing, ct);

    public void TellAfterCommit(Conversation conversation) =>
        live.TellAfterCommit(conversation, LiveEventNames.ActivitiesChanged, new LiveActivitiesChanged(conversation.Id));

    /// <summary>For a guardian who may write now, while the IEP is Active.</summary>
    private async Task<Result<(Conversation, ActivityRequest)>> ForGuardianAsync(
        Result<(Conversation Conversation, Participant Caller)> found, Func<ActivityRequest, bool> hasIt, Error missing, CancellationToken ct)
    {
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Conversation conversation, Participant caller) = found.Value;
        if (!ActivityRequest.MayBeMarkedBy(caller))
        {
            return ConversationsErrors.MarkingNotAllowed;
        }

        Result allowed = await access.MayWriteAsync(conversation, caller, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        ActivityRequest? request = await db.ActivityRequests.Include(r => r.Activities).ThenInclude(a => a.Marks)
            .SingleOrDefaultAsync(r => r.ConversationId == conversation.Id, ct);
        return request is null || !hasIt(request) ? missing
            : (await families.WhichAreActiveAsync([request.IepId], ct)).Count == 0 ? ConversationsErrors.IepEnded
            : (conversation, request);
    }
}

internal sealed class MarkActivityDoneValidator : AbstractValidator<MarkActivityDoneCommand>
{
    public MarkActivityDoneValidator()
    {
        RuleFor(c => c.Note).MaximumLength(Message.TextMaxLength);
        RuleFor(c => c.Photos).Must(p => p.Count <= 1)
            .WithErrorCode("conversations.activity_requests.one_photo").WithMessage("A done mark has at most one photo.");
    }
}

internal sealed class MarkActivityDoneHandler(
    ConversationsDbContext db, DoneMarkWrites marks, AttachmentWrites attachments, ActivityReads reads, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<MarkActivityDoneCommand, ActivityItem>
{
    public async Task<Result<ActivityItem>> HandleAsync(MarkActivityDoneCommand command, CancellationToken ct = default)
    {
        Result<(Conversation, ActivityRequest)> found = await FindAsync(marks.FindAsync);
        if (found.IsFailure)
        {
            return found.Error;
        }

        // Before the lock, like the files of a message.
        Result<AttachmentFile[]> stored = await attachments.StoreAsync(command.Photos, ct, onlyImages: true);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        found = await FindAsync(marks.OpenAsync);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Conversation conversation, ActivityRequest request) = found.Value;
        Result<DoneMark> marked = request.MarkDone(
            command.ActivityId, currentUser.UserId ?? Guid.Empty, command.Note, stored.Value!.SingleOrDefault(), clock.GetUtcNow());
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        marks.TellAfterCommit(conversation);
        await db.SaveChangesAsync(ct);
        return await reads.OneAsync(request.Activities.Single(a => a.Id == command.ActivityId), ct);

        Task<Result<(Conversation, ActivityRequest)>> FindAsync(
            Func<Guid, Func<ActivityRequest, bool>, Error, CancellationToken, Task<Result<(Conversation, ActivityRequest)>>> find) =>
            find(command.ConversationId, r => r.Activities.Any(a => a.Id == command.ActivityId), ConversationsErrors.ActivityNotFound, ct);
    }
}

internal sealed class RemoveDoneMarkHandler(ConversationsDbContext db, DoneMarkWrites marks, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<RemoveDoneMarkCommand>
{
    public async Task<Result> HandleAsync(RemoveDoneMarkCommand command, CancellationToken ct = default)
    {
        Result<(Conversation, ActivityRequest)> opened = await marks.OpenAsync(
            command.ConversationId, r => r.Activities.Any(a => a.Marks.Any(m => m.Id == command.DoneMarkId)), ConversationsErrors.DoneMarkNotFound, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        (Conversation conversation, ActivityRequest request) = opened.Value;
        Result removed = request.RemoveMark(command.DoneMarkId, currentUser.UserId ?? Guid.Empty, clock.GetUtcNow());
        if (removed.IsSuccess)
        {
            marks.TellAfterCommit(conversation);
            await db.SaveChangesAsync(ct);
        }

        return removed;
    }
}
