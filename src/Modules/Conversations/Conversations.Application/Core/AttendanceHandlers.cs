using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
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
    public ReadConversationValidator() => RuleFor(c => c.MessageId).NotEmpty();
}

internal sealed class ReadConversationHandler(
    ConversationsDbContext db, ConversationAccess access, ReadMarkWrites marks, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ReadConversationCommand>
{
    public async Task<Result> HandleAsync(ReadConversationCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        // Accepted, so a client needs no rule of its own about whose reading counts.
        if (caller.Visibility.HasFlag(ParticipantVisibility.ReadingIsRecorded)
            && await marks.ReadUpToAsync(conversation.Id, command.MessageId, ct) is { IsFailure: true } refused)
        {
            return refused;
        }

        // Also when they were shown as much before: they may have been told of it only since then.
        db.Outbox().Enqueue(new ConversationRead(
            Guid.CreateVersion7(), clock.GetUtcNow(), conversation.Id, currentUser.UserId ?? Guid.Empty, command.MessageId));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
