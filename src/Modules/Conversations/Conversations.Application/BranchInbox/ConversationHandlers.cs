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
        await reads.PageAsync(
            new ParticipantPeople(ParticipantSources.Guardians, UserId: null), await students.GetChildrenAsync(currentUser.UserId ?? Guid.Empty, ct), overdueInBranch: null, query.Page, query.PageSize, ct);
}

internal sealed class GetBranchInboxHandler(
    SupervisorAccess supervisors, IUserDirectory users, IStudentDirectory students, ConversationReads reads, ICurrentUser currentUser)
    : IQueryHandler<GetBranchInboxQuery, PageResponse<ConversationItem>>
{
    public async Task<Result<PageResponse<ConversationItem>>> HandleAsync(GetBranchInboxQuery query, CancellationToken ct = default)
    {
        Guid me = currentUser.UserId ?? Guid.Empty;
        string? source = await supervisors.IsSupervisorOfAsync(query.BranchId, ct) ? ParticipantSources.Supervisors
            : (await users.GetOrganizationAdministratorsAsync(ct)).Contains(me) ? ParticipantSources.OrganizationAdministrators
            : (await users.GetManagersAndCoordinatorsOfBranchAsync(query.BranchId, ct)).Contains(me) ? ParticipantSources.BranchReaders
            : null;
        return source is not null
            ? await reads.PageAsync(
                new ParticipantPeople(source, UserId: null), await students.GetIdsInBranchAsync(query.BranchId, ct),
                overdueInBranch: source == ParticipantSources.BranchReaders ? null : query.BranchId, query.Page, query.PageSize, ct)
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
    ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, MessageReads reads, BranchInboxWrites inbox)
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

        await inbox.ChangeLockedAsync(conversation, entry => entry.MessageWritten(caller, conversation.LastMessageAt), ct);
        await db.SaveChangesAsync(ct);
        return await reads.OneAsync(written.Value!.Id, caller, ct);
    }
}
