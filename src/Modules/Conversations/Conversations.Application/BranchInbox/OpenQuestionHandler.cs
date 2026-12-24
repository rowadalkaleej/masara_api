using BuildingBlocks;
using BuildingBlocks.Messaging;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Organization.Contracts.Directory;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

internal sealed class OpenQuestionValidator : AbstractValidator<OpenQuestionCommand>
{
    public OpenQuestionValidator()
    {
        RuleFor(c => c.StudentId).NotEmpty();
        RuleFor(c => c.Title).NotEmpty().MaximumLength(Conversation.TitleMaxLength);
        RuleFor(c => c.Message).NotEmpty().MaximumLength(Message.TextMaxLength);
    }
}

internal sealed class OpenQuestionHandler(
    ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, ConversationReads reads,
    IStudentDirectory students, IBranchDirectory branches, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<OpenQuestionCommand, ConversationDetails>
{
    public async Task<Result<ConversationDetails>> HandleAsync(OpenQuestionCommand command, CancellationToken ct = default)
    {
        var question = Conversation.Open(command.StudentId, command.Title, Question.Participants, currentUser.UserId ?? Guid.Empty, clock.GetUtcNow());

        // Only a guardian opens a Question, not someone who would take part in it as a Supervisor.
        if (await access.CallerInAsync(question, ct) is not { Source: ParticipantSources.Guardians } guardian)
        {
            return ConversationsErrors.StudentNotFound;
        }

        // No Supervisor reaches a deactivated branch, the Head Supervisor included, so nobody could answer.
        StudentSummary student = (await students.GetAsync([command.StudentId], ct)).Single();
        if (await branches.GetAsync(student.BranchId, ct) is not { IsActive: true })
        {
            return ConversationsErrors.BranchInactive;
        }

        db.Conversations.Add(question);
        Result<Message> written = writes.Write(question, guardian, command.Message);
        if (written.IsFailure)
        {
            return written.Error;
        }

        db.InboxEntries.Add(InboxEntry.Create(question, ConversationKind.Question, guardian));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(question.Id, ct);
    }
}
