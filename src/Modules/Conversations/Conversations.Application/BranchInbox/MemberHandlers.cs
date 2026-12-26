using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

internal static class MemberPermissions
{
    public static IRuleBuilderOptions<T, string> IsMemberPermission<T>(this IRuleBuilder<T, string> permission) =>
        permission.Must(p => Enum.GetNames<ParticipantPermission>().Contains(p)).WithMessage("The permission is Read or ReadAndWrite.");
}

internal sealed class ListMemberCandidatesHandler(MemberWrites members, CareTeamReads careTeam, IStudentDirectory students, PeopleReads people)
    : IQueryHandler<ListMemberCandidatesQuery, IReadOnlyList<ConversationPerson>>
{
    public async Task<Result<IReadOnlyList<ConversationPerson>>> HandleAsync(ListMemberCandidatesQuery query, CancellationToken ct = default)
    {
        Result<Conversation> found = await members.FindAsync(query.ConversationId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Conversation conversation = found.Value!;
        StudentSummary student = (await students.GetAsync([conversation.StudentId], ct)).Single();
        IEnumerable<Guid> others = (await careTeam.OfAsync(student, ct)).Where(u => conversation.FindAdded(u) is null);
        return (await people.GetAsync(others, ct)).Values.OrderBy(p => p.FullName, StringComparer.Ordinal).ThenBy(p => p.UserId).ToArray();
    }
}

internal sealed class AddMemberValidator : AbstractValidator<AddMemberCommand>
{
    public AddMemberValidator()
    {
        RuleFor(c => c.UserId).NotEmpty();
        RuleFor(c => c.Permission).IsMemberPermission();
    }
}

internal sealed class AddMemberHandler(
    ConversationsDbContext db, MemberWrites members, MemberReads reads, CareTeamReads careTeam, IStudentDirectory students, ICurrentUser currentUser,
    TimeProvider clock) : ICommandHandler<AddMemberCommand, ConversationMember>
{
    public async Task<Result<ConversationMember>> HandleAsync(AddMemberCommand command, CancellationToken ct = default)
    {
        Result<Conversation> opened = await members.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        Conversation conversation = opened.Value!;
        StudentSummary student = (await students.GetAsync([conversation.StudentId], ct)).Single();
        if (!(await careTeam.OfAsync(student, ct)).Contains(command.UserId))
        {
            return ConversationsErrors.MemberNotOnCareTeam;
        }

        DateTimeOffset now = clock.GetUtcNow();
        Result<Participant> added = conversation.Add(
            CareTeamMember.Rule(Enum.Parse<ParticipantPermission>(command.Permission)), command.UserId, currentUser.UserId ?? Guid.Empty, now);
        if (added.IsFailure)
        {
            return added.Error;
        }

        db.Outbox().Enqueue(new ConversationMemberAdded(Guid.CreateVersion7(), now, conversation.Id, added.Value!.Id));
        members.TellAfterCommit(conversation);
        await db.SaveChangesAsync(ct);
        return await reads.OneAsync(conversation, added.Value, ct);
    }
}

internal sealed class SetMemberPermissionValidator : AbstractValidator<SetMemberPermissionCommand>
{
    public SetMemberPermissionValidator() => RuleFor(c => c.Permission).IsMemberPermission();
}

internal sealed class SetMemberPermissionHandler(ConversationsDbContext db, MemberWrites members, MemberReads reads)
    : ICommandHandler<SetMemberPermissionCommand, ConversationMember>
{
    public async Task<Result<ConversationMember>> HandleAsync(SetMemberPermissionCommand command, CancellationToken ct = default)
    {
        Result<Conversation> opened = await members.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        if (opened.Value!.FindAdded(command.UserId) is not { } member)
        {
            return ConversationsErrors.MemberNotFound;
        }

        if (member.Allow(Enum.Parse<ParticipantPermission>(command.Permission)))
        {
            members.TellAfterCommit(opened.Value);
            await db.SaveChangesAsync(ct);
        }

        return await reads.OneAsync(opened.Value, member, ct);
    }
}

internal sealed class RemoveMemberHandler(ConversationsDbContext db, MemberWrites members, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<RemoveMemberCommand>
{
    public async Task<Result> HandleAsync(RemoveMemberCommand command, CancellationToken ct = default)
    {
        Result<Conversation> opened = await members.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        if (opened.Value!.FindAdded(command.UserId) is not { } member)
        {
            return ConversationsErrors.MemberNotFound;
        }

        member.Remove(currentUser.UserId ?? Guid.Empty, clock.GetUtcNow());
        members.TellAfterCommit(opened.Value, removed: command.UserId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ListAddedConversationsHandler(ConversationsDbContext db, CareTeamReads careTeam, ConversationReads reads, ICurrentUser currentUser)
    : IQueryHandler<ListAddedConversationsQuery, PageResponse<ConversationItem>>
{
    public async Task<Result<PageResponse<ConversationItem>>> HandleAsync(ListAddedConversationsQuery query, CancellationToken ct = default)
    {
        Guid me = currentUser.UserId ?? Guid.Empty;
        Guid[] about = await db.Conversations.Where(c => c.Participants.Any(p => p.UserId == me && p.RemovedAt == null))
            .Select(c => c.StudentId).Distinct().ToArrayAsync(ct);
        return await reads.PageAsync(
            new ParticipantPeople(ParticipantSources.CareTeamMembers, me), await careTeam.StudentsOfCallerAsync(about, ct), overdueInBranch: null, withHidden: false,
            query.Page, query.PageSize, ct);
    }
}
