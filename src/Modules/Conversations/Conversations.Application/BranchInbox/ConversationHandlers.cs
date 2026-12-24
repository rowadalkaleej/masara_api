using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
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
            ? await reads.DetailsAsync(found.Conversation, found.Caller, ct)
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
        Guid me = currentUser.UserId ?? Guid.Empty;
        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(me, ct);
        string? source = held.IsHeadSupervisor || held.SupervisorBranchIds.Contains(query.BranchId) ? ParticipantSources.Supervisors
            : (await users.GetOrganizationAdministratorsAsync(ct)).Contains(me) ? ParticipantSources.OrganizationAdministrators
            : null;
        return source is not null
            ? await reads.PageAsync(source, await students.GetIdsInBranchAsync(query.BranchId, ct), query.Page, query.PageSize, ct)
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

internal sealed class WriteMessageHandler(
    ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, MessageReads reads, LiveWrites live)
    : ICommandHandler<WriteMessageCommand, ConversationMessageItem>
{
    public async Task<Result<ConversationMessageItem>> HandleAsync(WriteMessageCommand command, CancellationToken ct = default)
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

        Result<Message> written = await writes.WriteInOpenAsync(conversation, caller, command.Text, command.Files, ct);
        if (written.IsFailure)
        {
            return written.Error;
        }

        // Read after the lock: another message may just have changed it.
        InboxEntry entry = await db.InboxEntries.SingleAsync(e => e.ConversationId == conversation.Id, ct);
        ConversationStatus before = entry.Status;
        entry.MessageWritten(caller);
        if (entry.Status != before)
        {
            live.TellAfterCommit(conversation, LiveEventNames.StatusChanged,
                new LiveStatusChanged(conversation.Id, entry.Status.ToString(), conversation.LastMessageAt));
        }

        await db.SaveChangesAsync(ct);
        return await reads.OneAsync(written.Value!.Id, caller, ct);
    }
}
