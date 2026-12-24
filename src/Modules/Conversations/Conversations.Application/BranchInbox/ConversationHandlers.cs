using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

internal sealed class GetConversationHandler(ConversationAccess access, ConversationReads reads) : IQueryHandler<GetConversationQuery, ConversationDetails>
{
    public async Task<Result<ConversationDetails>> HandleAsync(GetConversationQuery query, CancellationToken ct = default) =>
        await access.FindAsync(query.Id, ct) is { } found
            ? await reads.DetailsAsync(found.Conversation.Id, ct)
            : ConversationsErrors.ConversationNotFound;
}

internal sealed class ListMyConversationsHandler(IStudentDirectory students, ConversationReads reads, ICurrentUser currentUser)
    : IQueryHandler<ListMyConversationsQuery, PageResponse<ConversationItem>>
{
    public async Task<Result<PageResponse<ConversationItem>>> HandleAsync(ListMyConversationsQuery query, CancellationToken ct = default) =>
        await reads.PageAsync(ParticipantSources.Guardians, await students.GetChildrenAsync(currentUser.UserId ?? Guid.Empty, ct), query.Page, query.PageSize, ct);
}

internal sealed class GetBranchInboxHandler(IUserDirectory users, IStudentDirectory students, ConversationReads reads, ICurrentUser currentUser)
    : IQueryHandler<GetBranchInboxQuery, PageResponse<ConversationItem>>
{
    public async Task<Result<PageResponse<ConversationItem>>> HandleAsync(GetBranchInboxQuery query, CancellationToken ct = default)
    {
        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(currentUser.UserId ?? Guid.Empty, ct);
        return held.IsHeadSupervisor || held.SupervisorBranchIds.Contains(query.BranchId)
            ? await reads.PageAsync(ParticipantSources.Supervisors, await students.GetIdsInBranchAsync(query.BranchId, ct), query.Page, query.PageSize, ct)
            : ScopeErrors.NotFound;
    }
}

internal sealed class WriteMessageValidator : AbstractValidator<WriteMessageCommand>
{
    public WriteMessageValidator()
    {
        RuleFor(c => c.Text).NotEmpty().When(c => c.Files.Count == 0);
        RuleFor(c => c.Text).MaximumLength(Message.TextMaxLength);
        RuleFor(c => c.Files).WithinFileCount();
    }
}

internal sealed class WriteMessageHandler(ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, ConversationReads reads)
    : ICommandHandler<WriteMessageCommand, ConversationMessageItem>
{
    public async Task<Result<ConversationMessageItem>> HandleAsync(WriteMessageCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        Result<Message> written = await writes.WriteInOpenAsync(conversation, caller, command.Text, command.Files, ct);
        if (written.IsFailure)
        {
            return written.Error;
        }

        // Read after the lock: another message may just have changed it.
        InboxEntry entry = await db.InboxEntries.SingleAsync(e => e.ConversationId == conversation.Id, ct);
        entry.MessageWritten(caller);
        await writes.SaveAsync(ct);
        return await reads.MessageAsync(written.Value!.Id, ct);
    }
}

internal sealed class EditMessageValidator : AbstractValidator<EditMessageCommand>
{
    // Whether it needs text depends on its files: the message decides.
    public EditMessageValidator() => RuleFor(c => c.Text).MaximumLength(Message.TextMaxLength);
}

internal sealed class EditMessageHandler(ConversationAccess access, ConversationWrites writes, ConversationReads reads)
    : ICommandHandler<EditMessageCommand, ConversationMessageItem>
{
    public async Task<Result<ConversationMessageItem>> HandleAsync(EditMessageCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, _))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        Result edited = await writes.EditAsync(conversation, command.MessageId, command.Text, ct);
        if (edited.IsFailure)
        {
            return edited.Error;
        }

        await writes.SaveAsync(ct);
        return await reads.MessageAsync(command.MessageId, ct);
    }
}

internal sealed class DeleteMessageHandler(ConversationAccess access, ConversationWrites writes) : ICommandHandler<DeleteMessageCommand>
{
    public async Task<Result> HandleAsync(DeleteMessageCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, _))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        Result deleted = await writes.DeleteAsync(conversation, command.MessageId, ct);
        if (deleted.IsSuccess)
        {
            await writes.SaveAsync(ct);
        }

        return deleted;
    }
}

internal sealed class HideMessageHandler(ConversationAccess access, ConversationWrites writes) : ICommandHandler<HideMessageCommand>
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
            await writes.SaveAsync(ct);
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
        if (await access.FindAsync(query.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        return caller.Moderation.HasFlag(ParticipantModeration.ReadsAudit)
            ? await audit.EntriesAsync(conversation.Id, ct)
            : ConversationsErrors.AuditNotAllowed;
    }
}
