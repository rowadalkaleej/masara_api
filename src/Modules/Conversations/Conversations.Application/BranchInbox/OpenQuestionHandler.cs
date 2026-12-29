using BuildingBlocks.Messaging;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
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

internal sealed class OpenQuestionHandler(ConversationAccess access, OpeningWrites opening) : ICommandHandler<OpenQuestionCommand, ConversationDetails>
{
    public async Task<Result<ConversationDetails>> HandleAsync(OpenQuestionCommand command, CancellationToken ct = default)
    {
        Conversation question = opening.New(command.StudentId, command.Title);

        // Only a guardian opens one here: not someone who would take part in it as a Supervisor, who has a route of their own, nor one
        // who only reads since the student left.
        return await access.CallerInAsync(question, ct) is { Source: ParticipantSources.Guardians, CanWrite: true } guardian
            ? await opening.OpenAsync(question, ConversationKind.Question, guardian, guardian, command.Message, command.Files, ct)
            : ConversationsErrors.StudentNotFound;
    }
}
