using BuildingBlocks;
using BuildingBlocks.Messaging;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

internal sealed class OpenQuestionValidator : AbstractValidator<OpenQuestionCommand>
{
    public OpenQuestionValidator()
    {
        RuleFor(c => c.StudentId).NotEmpty();
        RuleFor(c => c.Title).NotEmpty().MaximumLength(Conversation.TitleMaxLength);
        RuleFor(c => c.Message).NotEmpty().When(c => c.Files.Count == 0);
        RuleFor(c => c.Message).MaximumLength(Message.TextMaxLength);
        RuleFor(c => c.Files).WithinFileCount();
    }
}

internal sealed class OpenQuestionHandler(
    ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, ConversationReads reads, ICurrentUser currentUser, TimeProvider clock)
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

        db.Conversations.Add(question);
        Result<Message> written = await writes.WriteFirstAsync(question, guardian, command.Message, command.Files, ct);
        if (written.IsFailure)
        {
            return written.Error;
        }

        db.InboxEntries.Add(InboxEntry.Create(question, ConversationKind.Question, guardian));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(question.Id, guardian, ct);
    }
}
