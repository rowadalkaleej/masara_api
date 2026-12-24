using BuildingBlocks.Messaging;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using SharedKernel;

namespace Conversations.Application.Core;

// What is done to a message once it is written, the same in every kind of conversation.

internal sealed class EditMessageValidator : AbstractValidator<EditMessageCommand>
{
    // Whether it needs text depends on its files: the message decides.
    public EditMessageValidator() => RuleFor(c => c.Text).MaximumLength(Message.TextMaxLength);
}

internal sealed class EditMessageHandler(ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, MessageReads reads)
    : ICommandHandler<EditMessageCommand, ConversationMessageItem>
{
    public async Task<Result<ConversationMessageItem>> HandleAsync(EditMessageCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        Result allowed = await access.MayWriteAsync(conversation, caller, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        Result edited = await writes.EditAsync(conversation, caller, command.MessageId, command.Text, ct);
        if (edited.IsFailure)
        {
            return edited.Error;
        }

        await db.SaveChangesAsync(ct);
        return await reads.OneAsync(command.MessageId, caller, ct);
    }
}

internal sealed class DeleteMessageHandler(ConversationsDbContext db, ConversationAccess access, ConversationWrites writes) : ICommandHandler<DeleteMessageCommand>
{
    public async Task<Result> HandleAsync(DeleteMessageCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        Result allowed = await access.MayWriteAsync(conversation, caller, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        Result deleted = await writes.DeleteAsync(conversation, caller, command.MessageId, ct);
        if (deleted.IsSuccess)
        {
            await db.SaveChangesAsync(ct);
        }

        return deleted;
    }
}

internal sealed class HideMessageHandler(ConversationsDbContext db, ConversationAccess access, ConversationWrites writes) : ICommandHandler<HideMessageCommand>
{
    public async Task<Result> HandleAsync(HideMessageCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        Result hidden = await writes.HideAsync(conversation, caller, command.MessageId, ct);
        if (hidden.IsSuccess)
        {
            await db.SaveChangesAsync(ct);
        }

        return hidden;
    }
}

internal sealed class GetAttachmentHandler(ConversationAccess access, AttachmentReads attachments) : IQueryHandler<GetAttachmentQuery, AttachmentContent>
{
    public async Task<Result<AttachmentContent>> HandleAsync(GetAttachmentQuery query, CancellationToken ct = default) =>
        await access.FindAsync(query.ConversationId, ct) is null ? ConversationsErrors.ConversationNotFound
        : await attachments.OpenAsync(query.ConversationId, query.AttachmentId, ct) is { } file ? file
        : ConversationsErrors.AttachmentNotFound;
}

internal sealed class GetConversationAuditHandler(ConversationAccess access, AuditReads audit)
    : IQueryHandler<GetConversationAuditQuery, IReadOnlyList<ConversationAuditItem>>
{
    public async Task<Result<IReadOnlyList<ConversationAuditItem>>> HandleAsync(GetConversationAuditQuery query, CancellationToken ct = default)
    {
        // Whoever takes part goes by what their participant may do, also when they could read it from outside.
        if (await access.FindAsync(query.ConversationId, ct) is not var (conversation, caller))
        {
            return await access.ReadsAuditFromOutsideAsync(query.ConversationId, ct)
                ? await audit.EntriesAsync(query.ConversationId, ct)
                : ConversationsErrors.ConversationNotFound;
        }

        return caller.Moderation.HasFlag(ParticipantModeration.ReadsAudit)
            ? await audit.EntriesAsync(conversation.Id, ct)
            : ConversationsErrors.AuditNotAllowed;
    }
}
