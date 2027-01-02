using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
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

internal static class HistoryReasons
{
    public static IRuleBuilderOptions<T, string> IsHistoryReason<T>(this IRuleBuilder<T, string> reason) =>
        reason.NotEmpty().MaximumLength(ConversationAuditEntry.ReasonMaxLength);
}

internal sealed class HideConversationValidator : AbstractValidator<HideConversationCommand>
{
    public HideConversationValidator() => RuleFor(c => c.Reason).IsHistoryReason();
}

internal sealed class HideConversationHandler(
    ConversationsDbContext db, HistoryWrites history, BranchInboxWrites inbox, LiveWrites live, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<HideConversationCommand>
{
    public async Task<Result> HandleAsync(HideConversationCommand command, CancellationToken ct = default)
    {
        Result<Conversation> opened = await history.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        Conversation conversation = opened.Value!;
        var before = TookPart.In(conversation);
        Result<ConversationAuditEntry> hidden = conversation.Hide(currentUser.UserId ?? Guid.Empty, command.Reason, clock.GetUtcNow());
        if (hidden.IsFailure)
        {
            return hidden.Error;
        }

        db.AuditEntries.Add(hidden.Value!);
        await inbox.ChangeLockedAsync(conversation, entry => entry.LeaveNothingToAnswer(clock.GetUtcNow()), ct);
        history.StopTypingAfterCommit(conversation);
        live.TellReachAfterCommit(conversation, before);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ListMoveCandidatesHandler(HistoryWrites history, IStudentDirectory students)
    : IQueryHandler<ListMoveCandidatesQuery, IReadOnlyList<ConversationStudent>>
{
    public async Task<Result<IReadOnlyList<ConversationStudent>>> HandleAsync(ListMoveCandidatesQuery query, CancellationToken ct = default)
    {
        Result<Conversation> found = await history.FindAsync(query.ConversationId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IReadOnlyList<StudentSummary> others = await students.GetAsync(await history.StudentsToMoveToAsync(found.Value!, ct), ct);
        return others.OrderBy(s => s.FullNameAr, PersonSort.Names).Select(s => new ConversationStudent(s.Id, s.FullNameAr, s.FullNameEn)).ToArray();
    }
}

internal sealed class MoveConversationValidator : AbstractValidator<MoveConversationCommand>
{
    public MoveConversationValidator()
    {
        RuleFor(c => c.StudentId).NotEmpty();
        RuleFor(c => c.Reason).IsHistoryReason();
    }
}

internal sealed class MoveConversationHandler(
    ConversationsDbContext db, HistoryWrites history, BranchInboxWrites inbox, IStudentDirectory students, LiveWrites live, ICurrentUser currentUser,
    TimeProvider clock)
    : ICommandHandler<MoveConversationCommand>
{
    public async Task<Result> HandleAsync(MoveConversationCommand command, CancellationToken ct = default)
    {
        Result<Conversation> opened = await history.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        Conversation conversation = opened.Value!;
        Result allowed = await history.MayMoveToAsync(conversation, command.StudentId, ct);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var before = TookPart.In(conversation);
        Result<ConversationAuditEntry> moved = conversation.MoveTo(command.StudentId, currentUser.UserId ?? Guid.Empty, command.Reason, clock.GetUtcNow());
        if (moved.IsFailure)
        {
            return moved.Error;
        }

        db.AuditEntries.Add(moved.Value!);

        // It waits as it did, unless the student has left the school: their conversations are closed.
        InboxEntry entry = await db.InboxEntries.SingleAsync(e => e.ConversationId == conversation.Id, ct);
        if ((await students.GetAsync([command.StudentId], ct)).Single() is { IsApplicantOrEnrolled: false })
        {
            entry.Close(clock.GetUtcNow());
            inbox.Answered(conversation);
        }

        Guid? first = await db.Messages.Where(m => m.ConversationId == conversation.Id).OrderBy(m => m.SentAt).ThenBy(m => m.Id).Select(m => (Guid?)m.Id).FirstOrDefaultAsync(ct);
        history.StopTypingAfterCommit(conversation);
        live.TellReachAfterCommit(conversation, before, new LiveEvent(LiveEventNames.ConversationOpened,
            new LiveConversationOpened(conversation.Id, first, entry.Status.ToString(), conversation.LastMessageAt)));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
