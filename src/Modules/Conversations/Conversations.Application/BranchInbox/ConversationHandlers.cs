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
            new ParticipantPeople(ParticipantSources.Guardians, UserId: null), await students.GetStudentsWithAccessAsync(currentUser.UserId ?? Guid.Empty, ct),
            overdueInBranch: null, withHidden: false, query.Page, query.PageSize, ct);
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
                overdueInBranch: source == ParticipantSources.BranchReaders ? null : query.BranchId,
                withHidden: source == ParticipantSources.Supervisors && await supervisors.IsHeadSupervisorAsync(ct), query.Page, query.PageSize, ct)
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
    ConversationsDbContext db, ConversationAccess access, AttachmentWrites attachments, ConversationWrites writes, MessageReads reads,
    BranchInboxWrites inbox)
    : ICommandHandler<WriteMessageCommand, ConversationMessageItem>
{
    public async Task<Result<ConversationMessageItem>> HandleAsync(WriteMessageCommand command, CancellationToken ct = default)
    {
        Result<(Conversation, Participant)> writer = await WriterAsync(await access.FindToChangeAsync(command.ConversationId, ct), ct);
        if (writer.IsFailure)
        {
            return writer.Error;
        }

        // Before the lock: storing a film takes a while.
        Result<AttachmentFile[]> stored = await attachments.StoreAsync(command.Files, ct);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        writer = await WriterAsync(await access.OpenFoundAsync(command.ConversationId, ct), ct);
        if (writer.IsFailure)
        {
            return writer.Error;
        }

        (Conversation conversation, Participant caller) = writer.Value;
        Result<Message> written = writes.Write(conversation, caller, command.Text, stored.Value!);
        if (written.IsFailure)
        {
            return written.Error;
        }

        await inbox.ChangeLockedAsync(conversation, entry => entry.MessageWritten(caller, conversation.LastMessageAt), ct);
        await db.SaveChangesAsync(ct);
        return await reads.OneAsync(written.Value!.Id, caller, ct);
    }

    private async Task<Result<(Conversation, Participant)>> WriterAsync(Result<(Conversation Conversation, Participant Caller)> found, CancellationToken ct) =>
        found.IsSuccess && await access.MayWriteAsync(found.Value.Conversation, found.Value.Caller, ct) is { IsFailure: true } refused ? refused.Error : found;
}
