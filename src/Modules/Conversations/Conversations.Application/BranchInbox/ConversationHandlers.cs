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
    public WriteMessageValidator() => RuleFor(c => c.Text).NotEmpty().MaximumLength(Message.TextMaxLength);
}

internal sealed class WriteMessageHandler(
    ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, ConversationReads reads, StudentBranchReads studentBranch)
    : ICommandHandler<WriteMessageCommand, ConversationMessageItem>
{
    public async Task<Result<ConversationMessageItem>> HandleAsync(WriteMessageCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        // A Supervisor who takes part has reached the branch, so it is active.
        if (caller.Source == ParticipantSources.Guardians && !await studentBranch.IsActiveAsync(conversation.StudentId, ct))
        {
            return ConversationsErrors.BranchInactive;
        }

        Result<Message> written = await writes.WriteInOpenAsync(conversation, caller, command.Text, ct);
        if (written.IsFailure)
        {
            return written.Error;
        }

        // Read after the lock: another message may just have changed it.
        InboxEntry entry = await db.InboxEntries.SingleAsync(e => e.ConversationId == conversation.Id, ct);
        entry.MessageWritten(caller);
        await db.SaveChangesAsync(ct);
        return await reads.MessageAsync(written.Value!, caller, ct);
    }
}
