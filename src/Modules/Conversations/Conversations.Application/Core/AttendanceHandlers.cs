using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.Core;

// What people do in a conversation without writing in it. Neither changes it, nor its status.

/// <summary>Answered from memory, so that what is said for every key asks the database nothing.</summary>
internal sealed class IsTypingJustToldHandler(TypingState typing, ICurrentUser currentUser, TimeProvider clock) : IQueryHandler<IsTypingJustToldQuery, bool>
{
    public Task<Result<bool>> HandleAsync(IsTypingJustToldQuery query, CancellationToken ct = default) =>
        Task.FromResult(Result.Success(typing.IsJustTold(query.ConversationId, currentUser.UserId ?? Guid.Empty, clock.GetUtcNow())));
}

internal sealed class TypeInConversationHandler(ConversationAccess access, TypingWrites typing) : ICommandHandler<TypeInConversationCommand>
{
    public async Task<Result> HandleAsync(TypeInConversationCommand command, CancellationToken ct = default)
    {
        Result<(Conversation, Participant)> found = await access.FindToChangeAsync(command.ConversationId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Conversation conversation, Participant caller) = found.Value;
        if (!caller.CanWrite)
        {
            return ConversationsErrors.ReadOnly;
        }

        typing.BeginAfterCommit(conversation, caller);
        return Result.Success();
    }
}

internal sealed class ReadConversationValidator : AbstractValidator<ReadConversationCommand>
{
    public ReadConversationValidator() => RuleFor(c => c.MessageId).NotEqual(Guid.Empty);
}

internal sealed class ReadConversationHandler(
    ConversationsDbContext db, ConversationAccess access, ReadMarkWrites marks, IEnumerable<ICountsAsMessage> counting, ICurrentUser currentUser,
    TimeProvider clock)
    : ICommandHandler<ReadConversationCommand>
{
    public async Task<Result> HandleAsync(ReadConversationCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        // There is nothing to name in a conversation without messages, and in no other is it left out.
        if (command.MessageId is null && await db.Messages.AnyAsync(m => m.ConversationId == conversation.Id, ct))
        {
            return new ValidationError([new FieldError("messageId", ValidationErrorCodes.Required, "Say up to which message it was read.")]);
        }

        // Accepted, so a client needs no rule of its own about whose reading counts.
        Guid me = currentUser.UserId ?? Guid.Empty;
        if (caller.Visibility.HasFlag(ParticipantVisibility.ReadingIsRecorded))
        {
            if (command.MessageId is { } messageId && await marks.ReadUpToAsync(conversation.Id, messageId, ct) is { IsFailure: true } refused)
            {
                return refused;
            }

            foreach (ICountsAsMessage other in counting)
            {
                await other.ReadAsync(conversation.Id, me, ct);
            }
        }

        // Also when they were shown as much before: they may have been told of it only since then.
        db.Outbox().Enqueue(new ConversationRead(
            Guid.CreateVersion7(), clock.GetUtcNow(), conversation.Id, me, command.MessageId));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
